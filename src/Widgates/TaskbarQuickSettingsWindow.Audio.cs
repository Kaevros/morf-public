using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Widgates
{
    internal sealed partial class TaskbarQuickSettingsWindow
    {
        private SystemVolumeWatch volumeWatch;
        private int volumeEdit, brightnessEdit, volumeWrites;
        private string volumeEndpointId, pendingVolumeEndpoint;
        private bool volumeRefreshRunning, volumeRefreshNeeded;

        private void StartVolumeMonitoring()
        {
            int revision = generation;
            int queued = 0;
            volumeWatch = new SystemVolumeWatch(() =>
            {
                if (Dispatcher.HasShutdownStarted || Interlocked.Exchange(ref queued, 1) != 0) return;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
                {
                    Interlocked.Exchange(ref queued, 0);
                    if (Current(revision)) RefreshVolumeAsync();
                }));
            });
        }

        private void StopVolumeMonitoring()
        {
            volumeRefreshNeeded = false;
            var watch = volumeWatch;
            volumeWatch = null;
            if (watch == null) return;
            watch.Stop();
            Task cleanup = Task.Run(() => watch.Dispose());
        }

        internal async void RefreshVolumeAsync() { await RefreshVolumeCoreAsync(); }

        private async Task RefreshVolumeCoreAsync()
        {
            if (closed || !IsVisible) return;
            volumeRefreshNeeded = true;
            if (volumeRefreshRunning) return;
            volumeRefreshRunning = true;
            try
            {
                while (volumeRefreshNeeded && IsVisible && !closed && !pendingVolume.HasValue && volumeWrites == 0)
                {
                    volumeRefreshNeeded = false;
                    int revision = generation, edit = volumeEdit;
                    var watch = volumeWatch;
                    var state = watch == null ? new VolumeState() : await Task.Run(() => watch.Read());
                    if (!Current(revision) || edit != volumeEdit || volumeRefreshNeeded) continue;
                    if (!state.Available) state = await audio.ReadAsync();
                    if (edit == volumeEdit && !volumeRefreshNeeded) ApplyVolume(state, revision);
                }
            }
            finally { volumeRefreshRunning = false; }
        }
    }
}
