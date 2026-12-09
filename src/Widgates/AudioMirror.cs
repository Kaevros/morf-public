using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Widgates
{
    // One second maximum per output. Audio stays in RAM and is never written to disk.
    internal sealed class AudioFrameQueue
    {
        private readonly byte[] bytes;
        private int start, count;
        internal int Count { get { return count; } }
        internal AudioFrameQueue(int capacity) { if (capacity < 8 || capacity % 8 != 0) throw new ArgumentOutOfRangeException("capacity"); bytes = new byte[capacity]; }
        internal void Write(byte[] data, int length)
        {
            if (length < 0 || length > data.Length || length % 8 != 0) throw new ArgumentOutOfRangeException("length");
            int offset = Math.Max(0, length - bytes.Length); length -= offset;
            int discard = Math.Max(0, count + length - bytes.Length); start = (start + discard) % bytes.Length; count -= discard;
            int tail = (start + count) % bytes.Length, first = Math.Min(length, bytes.Length - tail);
            Buffer.BlockCopy(data, offset, bytes, tail, first); Buffer.BlockCopy(data, offset + first, bytes, 0, length - first); count += length;
        }
        internal int Read(byte[] output, int length)
        {
            if (length < 0 || length > output.Length || length % 8 != 0) throw new ArgumentOutOfRangeException("length");
            int read = Math.Min(length, count), first = Math.Min(read, bytes.Length - start);
            Buffer.BlockCopy(bytes, start, output, 0, first); Buffer.BlockCopy(bytes, 0, output, first, read - first);
            Array.Clear(output, read, length - read); start = (start + read) % bytes.Length; count -= read; return read;
        }
    }

    // Optional shared-mode endpoint loopback -> selected render endpoints. Every wait
    // is driven by WASAPI or Stop. No microphone, idle timer, driver or system routing writes.
    internal sealed class AudioMirror : IDisposable
    {
        internal const int MaximumTargets = 62; // WaitAny: stop + capture + render events, at most 64.
        private readonly object gate = new object();
        private readonly Dictionary<string, OutputLevel> levels = new Dictionary<string, OutputLevel>(StringComparer.OrdinalIgnoreCase);
        private EventWaitHandle stop;
        private Task worker;
        private volatile SourceLevel sourceLevel;
        private bool disposed, stopping;
        internal bool IsStopping { get { lock (gate) return stopping; } }
        internal event Action Changed;
        internal event Action LevelsChanged;

        private sealed class SourceLevel
        {
            internal readonly float Level;
            internal readonly bool Muted;
            internal SourceLevel(float level, bool muted) { Level = level; Muted = muted; }
        }

        private sealed class OutputLevel
        {
            private readonly AudioMirror mirror;
            internal volatile float Custom = -1;
            internal OutputLevel(AudioMirror mirror) { this.mirror = mirror; }
            internal float GetLevel(SourceLevel source)
            {
                float custom = Custom;
                return custom >= 0 ? custom : source == null ? 0 : source.Level;
            }
            internal float Value
            {
                get
                {
                    var source = mirror.sourceLevel;
                    return source == null || source.Muted ? 0 : GetLevel(source);
                }
            }
        }

        internal bool HasSourceLevel { get { return sourceLevel != null; } }

        internal float GetLevel(string id)
        {
            OutputLevel level;
            var source = sourceLevel;
            lock (gate) return levels.TryGetValue(id, out level) ? level.GetLevel(source) : source == null ? 0 : source.Level;
        }

        internal void SetLevel(string id, float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return;
            lock (gate) GetOutputLevel(id).Custom = Math.Max(0, Math.Min(1, value));
        }

        internal void ResetLevel(string id)
        {
            lock (gate) levels.Remove(id);
        }

        internal void ResetLevels()
        {
            lock (gate)
            {
                levels.Clear();
                sourceLevel = null;
            }
        }

        internal void SetSourceLevel(float level, bool muted)
        {
            if (float.IsNaN(level) || float.IsInfinity(level)) return;
            sourceLevel = new SourceLevel(Math.Max(0, Math.Min(1, level)), muted);
            var changed = LevelsChanged;
            if (changed != null) changed();
        }

        private OutputLevel GetOutputLevel(string id)
        {
            OutputLevel level;
            if (!levels.TryGetValue(id, out level)) levels.Add(id, level = new OutputLevel(this));
            return level;
        }

        internal string Failure { get; private set; }
        internal static bool ValidTargets(string source, string[] targets)
        {
            return !string.IsNullOrEmpty(source) && targets != null && targets.Length > 0 && targets.Length <= MaximumTargets
                && targets.All(x => !string.IsNullOrEmpty(x) && !string.Equals(x, source, StringComparison.OrdinalIgnoreCase)) && targets.Distinct(StringComparer.OrdinalIgnoreCase).Count() == targets.Length;
        }
        internal static Task ProbeAsync(string source, string target)
        {
            return Task.Run(() => {
                object enumerator = AudioDevices.Enumerator();
                AudioDevices.Device sourceDevice = null;
                try
                {
                    var endpoints = (AudioDevices.DeviceEnumerator)enumerator;
                    AudioDevices.Check(endpoints.GetDevice(source, out sourceDevice));
                    using (var probe = new AudioMirror())
                    using (var volume = new SourceVolumeWatch(sourceDevice, probe.SetSourceLevel))
                    using (var input = Stream.Open(endpoints, source, true))
                    using (var output = Stream.Open(endpoints, target, false, new OutputLevel(probe) { Custom = 0.5f })) { }
                }
                finally { AudioDevices.Release(sourceDevice); AudioDevices.Release(enumerator); }
            });
        }
        internal void Start(string source, string[] targets)
        {
            lock (gate)
            {
                if (disposed || (worker != null && !worker.IsCompleted) || !ValidTargets(source, targets)) return;
                if (stop != null) stop.Dispose(); stop = new EventWaitHandle(false, EventResetMode.ManualReset);
                var signal = stop;
                Failure = null;
                stopping = false;
                var outputIds = targets.ToArray();
                var targetLevels = outputIds.Select(GetOutputLevel).ToArray();
                worker = Task.Factory.StartNew(() => Run(source, outputIds, targetLevels, signal), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                worker.ContinueWith(_ => Notify());
            }
        }
        internal void Stop()
        {
            lock (gate) { if (stop != null && !disposed) { stopping = true; stop.Set(); } }
        }
        internal Task Completion { get { lock (gate) return worker ?? Task.FromResult(0); } }
        private void Notify() { var changed = Changed; if (changed != null) changed(); }
        private void Run(string source, string[] targets, OutputLevel[] targetLevels, EventWaitHandle signal)
        {
            var streams = new List<Stream>(); object enumerator = null; DeviceWatcher watcher = null; string failure = null;
            SourceVolumeWatch sourceVolume = null;
            try
            {
                enumerator = AudioDevices.Enumerator();
                watcher = new DeviceWatcher(signal, source, targets);
                AudioDevices.Check(((AudioDevices.DeviceEnumerator)enumerator).RegisterEndpointNotificationCallback(watcher));
                AudioDevices.Device current = null;
                try
                {
                    AudioDevices.Check(((AudioDevices.DeviceEnumerator)enumerator).GetDefaultAudioEndpoint(0, 1, out current));
                    string id;
                    AudioDevices.Check(current.GetId(out id));
                    if (!string.Equals(id, source, StringComparison.OrdinalIgnoreCase))
                    {
                        failure = "Varsayılan çıkış değişti.";
                        return;
                    }
                    if (signal.WaitOne(0)) return;
                    sourceVolume = new SourceVolumeWatch(current, SetSourceLevel);
                }
                finally { AudioDevices.Release(current); }
                if (signal.WaitOne(0)) return;
                var input = Stream.Open((AudioDevices.DeviceEnumerator)enumerator, source, true); streams.Add(input);
                for (int i = 0; i < targets.Length && !signal.WaitOne(0); i++)
                    streams.Add(Stream.Open((AudioDevices.DeviceEnumerator)enumerator, targets[i], false, targetLevels[i]));
                if (signal.WaitOne(0))
                {
                    if (watcher.Disconnected) failure = "Ses çıkışı değişti veya bağlantısı kesildi.";
                    return;
                }
                foreach (var stream in streams) { if (!stream.Input) stream.RenderSilence(); AudioDevices.Check(stream.Client.Start()); }
                var outputs = streams.Where(x => !x.Input).ToArray();
                var handles = new WaitHandle[] { signal }.Concat(streams.Select(x => (WaitHandle)x.Event)).ToArray();
                var scratch = new byte[48000 * 8];
                while (true)
                {
                    int signalled = WaitHandle.WaitAny(handles);
                    if (signalled == 0) break;
                    if (signalled == 1)
                    {
                        uint packet; AudioDevices.Check(input.Capture.GetNextPacketSize(out packet));
                        while (packet > 0 && !signal.WaitOne(0))
                        {
                            IntPtr data; uint frames, flags; ulong position, clock;
                            AudioDevices.Check(input.Capture.GetBuffer(out data, out frames, out flags, out position, out clock));
                            try
                            {
                                int length = checked((int)frames * 8);
                                if (length > scratch.Length) throw new InvalidOperationException("Audio packet limit");
                                if ((flags & 2) != 0) Array.Clear(scratch, 0, length); else Marshal.Copy(data, scratch, 0, length);
                                foreach (var output in outputs) output.Queue.Write(scratch, length);
                            }
                            finally { AudioDevices.Check(input.Capture.ReleaseBuffer(frames)); }
                            AudioDevices.Check(input.Capture.GetNextPacketSize(out packet));
                        }
                    }
                    else streams[signalled - 1].RenderQueued();
                }
                if (watcher.Disconnected) failure = "Ses çıkışı değişti veya bağlantısı kesildi.";
            }
            catch (Exception error)
            {
                failure = "Ses çoğaltma kullanılamıyor (" + error.HResult.ToString("X8") + "). Çıkışları ve paylaşımlı ses desteğini kontrol edin.";
            }
            finally
            {
                foreach (var stream in streams) stream.Dispose();
                if (sourceVolume != null) sourceVolume.Dispose();
                if (enumerator != null && watcher != null) { try { ((AudioDevices.DeviceEnumerator)enumerator).UnregisterEndpointNotificationCallback(watcher); } catch (COMException) { } }
                AudioDevices.Release(enumerator);
                Failure = failure;
            }
        }
        public void Dispose()
        {
            Task running; lock (gate) { if (disposed) return; disposed = true; if (stop != null) stop.Set(); running = worker; Changed = null; LevelsChanged = null; }
            // The worker owns all native objects and its wait handle until it has exited.
            if (running != null) running.ContinueWith(_ => { lock (gate) { if (stop != null) { stop.Dispose(); stop = null; } } });
            else lock (gate) { if (stop != null) { stop.Dispose(); stop = null; } }
        }
        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class SourceVolumeWatch : AudioDevices.EndpointEvents, IDisposable
        {
            private readonly object gate = new object();
            private readonly Action<float, bool> changed;
            private AudioDevices.EndpointVolume endpoint;
            private bool notified, stopped;

            internal SourceVolumeWatch(AudioDevices.Device source, Action<float, bool> changed)
            {
                this.changed = changed;
                endpoint = (AudioDevices.EndpointVolume)AudioDevices.Activate(source, typeof(AudioDevices.EndpointVolume).GUID.ToString());
                try
                {
                    AudioDevices.Check(endpoint.RegisterControlChangeNotify(this));
                    float level;
                    bool muted;
                    AudioDevices.Check(endpoint.GetMasterVolumeLevelScalar(out level));
                    AudioDevices.Check(endpoint.GetMute(out muted));
                    lock (gate) { if (!notified) changed(level, muted); }
                }
                catch { Dispose(); throw; }
            }

            public int OnNotify(IntPtr data)
            {
                if (data == IntPtr.Zero) return 0;
                var notification = (VolumeNotification)Marshal.PtrToStructure(data, typeof(VolumeNotification));
                lock (gate)
                {
                    if (!stopped)
                    {
                        notified = true;
                        try { changed(notification.Level, notification.Muted != 0); } catch (InvalidOperationException) { }
                    }
                }
                return 0;
            }

            public void Dispose()
            {
                lock (gate) stopped = true;
                try { endpoint.UnregisterControlChangeNotify(this); } catch (COMException) { }
                finally { AudioDevices.Release(endpoint); }
            }

            [StructLayout(LayoutKind.Sequential)]
            private struct VolumeNotification
            {
                internal Guid Context;
                internal int Muted;
                internal float Level;
            }
        }
        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class DeviceWatcher : AudioDevices.DeviceEvents
        {
            private readonly EventWaitHandle signal;
            private readonly string source;
            private readonly string[] targets;
            internal volatile bool Disconnected;
            internal DeviceWatcher(EventWaitHandle signal, string source, string[] targets) { this.signal = signal; this.source = source; this.targets = targets; }
            private int Disconnect()
            {
                Disconnected = true;
                try { signal.Set(); } catch (ObjectDisposedException) { }
                return 0;
            }
            private int Change(string id) { return string.Equals(id, source, StringComparison.OrdinalIgnoreCase) || targets.Contains(id, StringComparer.OrdinalIgnoreCase) ? Disconnect() : 0; }
            public int OnDeviceStateChanged(string id, uint state) { return state == 1 ? 0 : Change(id); }
            public int OnDeviceAdded(string id) { return 0; }
            public int OnDeviceRemoved(string id) { return Change(id); }
            public int OnDefaultDeviceChanged(int flow, int role, string id) { return flow == 0 && role == 1 && !string.Equals(id, source, StringComparison.OrdinalIgnoreCase) ? Disconnect() : 0; }
            public int OnPropertyValueChanged(string id, AudioDevices.PropertyKey key) { return 0; }
        }
        private sealed class Stream : IDisposable
        {
            internal AudioClient Client; internal CaptureClient Capture; internal RenderClient Render;
            internal EventWaitHandle Event; internal bool Input; internal uint Frames; internal AudioFrameQueue Queue;
            private object clientObject, service, volumeService;
            private AudioStreamVolume volume;
            private OutputLevel level;
            private float[] channelLevels;
            private float appliedLevel = 1;
            private byte[] scratch;
            internal static Stream Open(AudioDevices.DeviceEnumerator enumerator, string id, bool input, OutputLevel level = null)
            {
                var stream = new Stream { Input = input }; AudioDevices.Device device = null; IntPtr format = IntPtr.Zero;
                try
                {
                    AudioDevices.Check(enumerator.GetDevice(id, out device));
                    stream.clientObject = AudioDevices.Activate(device, "1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"); stream.Client = (AudioClient)stream.clientObject;
                    var wave = new WaveFormat { Tag = 3, Channels = 2, Rate = 48000, Bytes = 384000, Align = 8, Bits = 32 };
                    format = Marshal.AllocCoTaskMem(Marshal.SizeOf(typeof(WaveFormat))); Marshal.StructureToPtr(wave, format, false);
                    AudioDevices.Check(stream.Client.Initialize(0, 0x88040000u | (input ? 0x20000u : 0), 1000000, 0, format, IntPtr.Zero));
                    AudioDevices.Check(stream.Client.GetBufferSize(out stream.Frames));
                    if (stream.Frames == 0 || stream.Frames > 48000) throw new InvalidOperationException("Audio buffer limit");
                    stream.Event = new EventWaitHandle(false, EventResetMode.AutoReset);
                    AudioDevices.Check(stream.Client.SetEventHandle(stream.Event.SafeWaitHandle.DangerousGetHandle()));
                    Guid serviceId = new Guid(input ? "C8ADBD64-E71E-48A0-A4DE-185C395CD317" : "F294ACFC-3146-4483-A7BF-ADDCA7C260E2");
                    AudioDevices.Check(stream.Client.GetService(ref serviceId, out stream.service));
                    if (input) stream.Capture = (CaptureClient)stream.service;
                    else
                    {
                        stream.Render = (RenderClient)stream.service;
                        stream.Queue = new AudioFrameQueue(48000 * 8);
                        stream.scratch = new byte[stream.Frames * 8];
                        if (level != null)
                        {
                            var volumeId = typeof(AudioStreamVolume).GUID;
                            AudioDevices.Check(stream.Client.GetService(ref volumeId, out stream.volumeService));
                            stream.volume = (AudioStreamVolume)stream.volumeService;
                            uint channels;
                            AudioDevices.Check(stream.volume.GetChannelCount(out channels));
                            if (channels != wave.Channels) throw new InvalidOperationException("Unexpected audio channel count");
                            stream.channelLevels = new float[channels];
                            stream.level = level;
                            stream.ApplyLevel();
                        }
                    }
                    return stream;
                }
                catch { stream.Dispose(); throw; }
                finally { if (format != IntPtr.Zero) Marshal.FreeCoTaskMem(format); AudioDevices.Release(device); }
            }
            internal void RenderSilence() { IntPtr data; AudioDevices.Check(Render.GetBuffer(Frames, out data)); AudioDevices.Check(Render.ReleaseBuffer(Frames, 2)); }
            internal void RenderQueued()
            {
                ApplyLevel();
                uint padding; AudioDevices.Check(Client.GetCurrentPadding(out padding));
                if (padding >= Frames) return; uint available = Frames - padding;
                int length = checked((int)available * 8); int read = Queue.Read(scratch, length); IntPtr destination;
                AudioDevices.Check(Render.GetBuffer(available, out destination));
                try { if (read > 0) Marshal.Copy(scratch, 0, destination, length); }
                finally { AudioDevices.Check(Render.ReleaseBuffer(available, read == 0 ? 2u : 0u)); }
            }
            private void ApplyLevel()
            {
                if (level == null) return;
                float value = level.Value;
                if (value == appliedLevel) return;
                for (int i = 0; i < channelLevels.Length; i++) channelLevels[i] = value;
                AudioDevices.Check(volume.SetAllVolumes((uint)channelLevels.Length, channelLevels));
                appliedLevel = value;
            }
            public void Dispose()
            {
                if (Client != null) { try { Client.Stop(); } catch (COMException) { } }
                AudioDevices.Release(volumeService); AudioDevices.Release(service); AudioDevices.Release(clientObject);
                volumeService = service = clientObject = null; Client = null;
                if (Event != null) { Event.Dispose(); Event = null; }
            }
        }
        [ComImport, Guid("93014887-242D-4068-8A15-CF5E93B90FE3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface AudioStreamVolume
        {
            [PreserveSig] int GetChannelCount(out uint count);
            [PreserveSig] int SetChannelVolume(uint index, float level);
            [PreserveSig] int GetChannelVolume(uint index, out float level);
            [PreserveSig] int SetAllVolumes(uint count, [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] float[] levels);
        }
        [StructLayout(LayoutKind.Sequential, Pack = 2)] private struct WaveFormat { internal ushort Tag, Channels; internal uint Rate, Bytes; internal ushort Align, Bits, Extra; }
        [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface AudioClient
        {
            [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, IntPtr format, IntPtr session);
            [PreserveSig] int GetBufferSize(out uint frames); [PreserveSig] int GetStreamLatency(out long latency); [PreserveSig] int GetCurrentPadding(out uint padding);
            [PreserveSig] int IsFormatSupported(int mode, IntPtr format, out IntPtr closest); [PreserveSig] int GetMixFormat(out IntPtr format);
            [PreserveSig] int GetDevicePeriod(out long normal, out long minimum); [PreserveSig] int Start(); [PreserveSig] int Stop(); [PreserveSig] int Reset();
            [PreserveSig] int SetEventHandle(IntPtr handle); [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
        }
        [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface CaptureClient
        {
            [PreserveSig] int GetBuffer(out IntPtr data, out uint frames, out uint flags, out ulong position, out ulong clock);
            [PreserveSig] int ReleaseBuffer(uint frames); [PreserveSig] int GetNextPacketSize(out uint frames);
        }
        [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)] private interface RenderClient
        { [PreserveSig] int GetBuffer(uint frames, out IntPtr data); [PreserveSig] int ReleaseBuffer(uint frames, uint flags); }
    }
}
