using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Widgates
{
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class SystemVolumeWatch : IDisposable, AudioDevices.DeviceEvents, AudioDevices.EndpointEvents
    {
        private readonly object gate = new object();
        private readonly Action changed;
        private AudioDevices.DeviceEnumerator enumerator;
        private AudioDevices.EndpointVolume endpoint;
        private string endpointId;
        private int rebind = 1;
        private int stopped;

        internal SystemVolumeWatch(Action changed) { this.changed = changed; }

        // Read and dispose run on a worker. The COM callbacks only post a signal.
        internal VolumeState Read()
        {
            lock (gate)
            {
                if (Volatile.Read(ref stopped) != 0) return new VolumeState();
                try
                {
                    if (enumerator == null) Start();
                    if (Interlocked.Exchange(ref rebind, 0) != 0) Bind();
                    if (endpoint == null) return new VolumeState();
                    float level;
                    bool muted;
                    AudioDevices.Check(endpoint.GetMasterVolumeLevelScalar(out level));
                    AudioDevices.Check(endpoint.GetMute(out muted));
                    return new VolumeState { Available = true, Level = level, Muted = muted, EndpointId = endpointId };
                }
                catch (Exception error)
                {
                    if (!(error is COMException) && !(error is InvalidCastException) && !(error is UnauthorizedAccessException)
                        && !(error is System.Security.SecurityException)) throw;
                    Interlocked.Exchange(ref rebind, 1);
                    return new VolumeState();
                }
            }
        }

        private void Start()
        {
            var devices = (AudioDevices.DeviceEnumerator)AudioDevices.Enumerator();
            try
            {
                AudioDevices.Check(devices.RegisterEndpointNotificationCallback(this));
                enumerator = devices;
            }
            finally { if (enumerator == null) AudioDevices.Release(devices); }
        }

        private void Bind()
        {
            ReleaseEndpoint();
            AudioDevices.Device device = null;
            object next = null;
            try
            {
                if (enumerator.GetDefaultAudioEndpoint(0, 1, out device) < 0) return;
                AudioDevices.Check(device.GetId(out endpointId));
                next = AudioDevices.Activate(device, typeof(AudioDevices.EndpointVolume).GUID.ToString());
                var volume = (AudioDevices.EndpointVolume)next;
                AudioDevices.Check(volume.RegisterControlChangeNotify(this));
                endpoint = volume;
                next = null;
            }
            finally { AudioDevices.Release(next); AudioDevices.Release(device); }
        }

        private int Signal(bool endpointChanged)
        {
            if (Volatile.Read(ref stopped) != 0) return 0;
            if (endpointChanged) Interlocked.Exchange(ref rebind, 1);
            try { changed(); }
            catch (InvalidOperationException) { }
            return 0;
        }

        public int OnNotify(IntPtr data) { return Signal(false); }
        public int OnDeviceStateChanged(string id, uint state) { return Signal(true); }
        public int OnDeviceAdded(string id) { return Signal(true); }
        public int OnDeviceRemoved(string id) { return Signal(true); }
        public int OnDefaultDeviceChanged(int flow, int role, string id) { return flow == 0 && role == 1 ? Signal(true) : 0; }
        public int OnPropertyValueChanged(string id, AudioDevices.PropertyKey key) { return 0; }

        internal void Stop() { Interlocked.Exchange(ref stopped, 1); }

        public void Dispose()
        {
            Stop();
            lock (gate)
            {
                ReleaseEndpoint();
                if (enumerator == null) return;
                try { enumerator.UnregisterEndpointNotificationCallback(this); }
                finally { AudioDevices.Release(enumerator); enumerator = null; }
            }
        }

        private void ReleaseEndpoint()
        {
            if (endpoint == null) return;
            try { endpoint.UnregisterControlChangeNotify(this); }
            finally { AudioDevices.Release(endpoint); endpoint = null; }
        }
    }
}
