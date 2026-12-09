using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Widgates
{
    // Created for the open page only. Callbacks schedule a device read and never touch the audio endpoints.
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    internal sealed class AudioOutputWatch : AudioDevices.DeviceEvents, IDisposable
    {
        private readonly object gate = new object();
        private readonly Action changed;
        private AudioDevices.DeviceEnumerator enumerator;
        private int stopped;

        internal AudioOutputWatch(Action changed) { this.changed = changed; }

        internal AudioDevice[] Read()
        {
            lock (gate)
            {
                if (Volatile.Read(ref stopped) != 0) return new AudioDevice[0];
                try
                {
                    if (enumerator == null)
                    {
                        var next = (AudioDevices.DeviceEnumerator)AudioDevices.Enumerator();
                        try { AudioDevices.Check(next.RegisterEndpointNotificationCallback(this)); enumerator = next; }
                        finally { if (enumerator == null) AudioDevices.Release(next); }
                    }
                    return AudioDevices.List(enumerator);
                }
                catch (COMException) { return new AudioDevice[0]; }
                catch (UnauthorizedAccessException) { return new AudioDevice[0]; }
                catch (System.Security.SecurityException) { return new AudioDevice[0]; }
                catch (InvalidCastException) { return new AudioDevice[0]; }
            }
        }

        private int Signal()
        {
            if (Volatile.Read(ref stopped) == 0)
                try { changed(); } catch (InvalidOperationException) { }
            return 0;
        }

        public int OnDeviceStateChanged(string id, uint state) { return Signal(); }
        public int OnDeviceAdded(string id) { return Signal(); }
        public int OnDeviceRemoved(string id) { return Signal(); }
        public int OnDefaultDeviceChanged(int flow, int role, string id) { return flow == 0 && role == 1 ? Signal() : 0; }
        public int OnPropertyValueChanged(string id, AudioDevices.PropertyKey key) { return key.Id == 14 ? Signal() : 0; }

        public void Dispose()
        {
            Interlocked.Exchange(ref stopped, 1);
            lock (gate)
            {
                if (enumerator == null) return;
                try { enumerator.UnregisterEndpointNotificationCallback(this); }
                finally { AudioDevices.Release(enumerator); enumerator = null; }
            }
        }
    }
}
