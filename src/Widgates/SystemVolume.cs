using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace Widgates
{
    internal struct VolumeState
    {
        internal bool Available, Muted;
        internal float Level;
        internal string EndpointId;
    }

    internal interface IVolumeEndpoint : IDisposable
    {
        VolumeState Read();
        void SetLevel(float value);
        void SetMute(bool muted);
    }

    internal sealed class SystemVolume
    {
        private readonly Func<IVolumeEndpoint> open;
        private readonly Func<bool> valid;
        private readonly SemaphoreSlim gate = new SemaphoreSlim(1);
        internal SystemVolume() : this(() => new WindowsVolumeEndpoint()) { }
        internal SystemVolume(Func<IVolumeEndpoint> open, Func<bool> valid = null) { this.open = open; this.valid = valid ?? (() => true); }
        internal Task<VolumeState> ReadAsync() { return UseAsync(endpoint => endpoint.Read()); }
        internal Task<VolumeState> SetLevelAsync(float level, string expectedEndpoint = null)
        {
            if (float.IsNaN(level) || float.IsInfinity(level)) return ReadAsync();
            return UseAsync(endpoint =>
            {
                var state = endpoint.Read();
                if (!CanWrite(state, expectedEndpoint)) return state;
                float value = Math.Max(0, Math.Min(1, level));
                endpoint.SetLevel(value);
                endpoint.SetMute(value == 0);
                return endpoint.Read();
            });
        }
        internal Task<VolumeState> ToggleMuteAsync(string expectedEndpoint = null)
        {
            return UseAsync(endpoint =>
            {
                var state = endpoint.Read();
                if (!CanWrite(state, expectedEndpoint)) return state;
                endpoint.SetMute(!state.Muted);
                return endpoint.Read();
            });
        }

        private static bool CanWrite(VolumeState state, string expectedEndpoint)
        {
            return state.Available && (expectedEndpoint == null || string.Equals(state.EndpointId, expectedEndpoint, StringComparison.Ordinal));
        }
        internal Task<VolumeState> AdjustAsync(int wheelDelta)
        {
            return UseAsync(endpoint =>
            {
                var state = endpoint.Read();
                if (!state.Available) return state;
                float next = Math.Max(0, Math.Min(1, state.Level + 0.02f * wheelDelta / 120f));
                endpoint.SetLevel(next);
                if (next == 0) endpoint.SetMute(true);
                else if (wheelDelta > 0 && state.Muted) endpoint.SetMute(false);
                return endpoint.Read();
            });
        }

        private async Task<VolumeState> UseAsync(Func<IVolumeEndpoint, VolumeState> action)
        {
            await gate.WaitAsync();
            try
            {
                return await Task.Run(() =>
                {
                    try { if (!valid()) return new VolumeState(); using (var endpoint = open()) return valid() ? action(endpoint) : new VolumeState(); }
                    catch (COMException) { return new VolumeState(); }
                    catch (InvalidCastException) { return new VolumeState(); }
                    catch (UnauthorizedAccessException) { return new VolumeState(); }
                    catch (System.Security.SecurityException) { return new VolumeState(); }
                });
            }
            finally { gate.Release(); }
        }
    }

    internal sealed class WindowsVolumeEndpoint : IVolumeEndpoint
    {
        private object enumeratorObject;
        private AudioDevices.Device device;
        private AudioDevices.EndpointVolume volume;
        private IAudioMeter peakMeter;
        private string endpointId;
        internal WindowsVolumeEndpoint(bool readPeak = false)
        {
            try
            {
                enumeratorObject = AudioDevices.Enumerator();
                var enumerator = (AudioDevices.DeviceEnumerator)enumeratorObject;
                Marshal.ThrowExceptionForHR(enumerator.GetDefaultAudioEndpoint(0, 1, out device));
                if (!readPeak) Marshal.ThrowExceptionForHR(device.GetId(out endpointId));
                volume = (AudioDevices.EndpointVolume)AudioDevices.Activate(device, "5CDF2C82-841E-4546-9722-0CF74078229A");
                if (readPeak)
                {
                    Guid id = typeof(IAudioMeter).GUID;
                    object endpoint;
                    Marshal.ThrowExceptionForHR(device.Activate(ref id, 23, IntPtr.Zero, out endpoint));
                    peakMeter = (IAudioMeter)endpoint;
                }
            }
            catch { Dispose(); throw; }
        }
        internal float ReadPeak()
        {
            bool muted;
            Marshal.ThrowExceptionForHR(volume.GetMute(out muted));
            if (muted) return 0;
            float peak;
            Marshal.ThrowExceptionForHR(peakMeter.GetPeakValue(out peak));
            return peak;
        }
        public VolumeState Read()
        {
            float level;
            bool muted;
            Marshal.ThrowExceptionForHR(volume.GetMasterVolumeLevelScalar(out level));
            Marshal.ThrowExceptionForHR(volume.GetMute(out muted));
            return new VolumeState { Available = true, Level = level, Muted = muted, EndpointId = endpointId };
        }
        public void SetLevel(float value) { Guid context = Guid.Empty; Marshal.ThrowExceptionForHR(volume.SetMasterVolumeLevelScalar(value, ref context)); }
        public void SetMute(bool muted) { Guid context = Guid.Empty; Marshal.ThrowExceptionForHR(volume.SetMute(muted, ref context)); }
        public void Dispose()
        {
            Release(peakMeter); Release(volume); Release(device); Release(enumeratorObject);
            peakMeter = null; volume = null; device = null; enumeratorObject = null;
        }
        private static void Release(object value) { if (value != null && Marshal.IsComObject(value)) Marshal.ReleaseComObject(value); }

        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioMeter
        {
            [PreserveSig] int GetPeakValue(out float value);
        }

    }
}
