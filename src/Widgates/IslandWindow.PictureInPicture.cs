using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;

namespace Widgates
{
    internal sealed partial class IslandWindow
    {
        private PictureInPictureBridge pictureInPicture;
        private PictureInPictureNativeController nativePip;
        private readonly PictureInPicturePlacement pipPlacement = new PictureInPicturePlacement();
        private bool pipRegistered;
        private string pipSetupFailure;
        private bool CanOpenPictureInPicture
        {
            get { return settings.PictureInPicture && pictureInPicture != null
                && PictureInPictureBridge.Matches(pictureInPicture.Current, media.SourceId, media.Title, media.Artist); }
        }
        private void ConfigurePictureInPicture()
        {
            if (!shellServices) return; // Offscreen previews never register integrations or open IPC.
            if (settings.PictureInPicture && !pipRegistered)
                pipRegistered = PictureInPictureRegistration.Ensure(out pipSetupFailure);
            if (pictureInPicture == null && settings.PictureInPicture && pipRegistered)
            {
                pictureInPicture = new PictureInPictureBridge();
                nativePip = new PictureInPictureNativeController(Dispatcher, (token, action, value) => pictureInPicture.CommandAsync(token, action, value));
                nativePip.FailureChanged += RefreshPictureInPictureStatus;
                pictureInPicture.Changed += () =>
                {
                    if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() => { if (!closed) UpdatePictureInPictureAction(); }));
                };
                pictureInPicture.RemoteSettingsChanged += (remoteSeek, remoteMode) =>
                {
                    if (!Dispatcher.HasShutdownStarted) Dispatcher.BeginInvoke(new Action(() =>
                    {
                        if (closed) return;
                        bool updated = false;
                        if (settings.PictureInPictureSeekSeconds != remoteSeek)
                        {
                            settings.PictureInPictureSeekSeconds = remoteSeek;
                            updated = true;
                        }
                        if (remoteMode.HasValue && settings.PictureInPictureMode != remoteMode.Value)
                        {
                            settings.PictureInPictureMode = remoteMode.Value;
                            updated = true;
                        }
                        if (updated) ApplySettings(true);
                    }));
                };
            }
            if (pictureInPicture != null) pictureInPicture.Configure(settings.PictureInPicture && pipRegistered, settings.PictureInPictureSeekSeconds,
                settings.PictureInPictureMode == PipMode.Advanced, settings.PictureInPictureMode == PipMode.Native);
            UpdatePictureInPictureAction();
        }
        private void UpdatePictureInPictureAction()
        {
            var current = settings.PictureInPicture && pictureInPicture != null ? pictureInPicture.Current : null;
            pipPlacement.Track(current != null && !current.NativePlayer ? current : null);
            if (nativePip != null) nativePip.Track(current, settings.PictureInPicture, settings.PictureInPictureSeekSeconds);
            RefreshPictureInPictureStatus();
            bool available = CanOpenPictureInPicture;
            MediaApplication known;
            bool music = MediaAppLauncher.TryIdentify(media.SourceId, out known);
            mediaApplicationButton.Focusable = available || music;
            expandedCoverBorder.Cursor = available ? Cursors.Hand : null;
            expandedCoverBorder.ToolTip = available ? "Videoyu PiP penceresinde göster" : null;
            compactCoverBorder.Cursor = available ? Cursors.Hand : null;
            compactCoverBorder.ToolTip = available ? "Videoyu PiP penceresinde göster" : null;
            AutomationProperties.SetName(mediaApplicationButton, available ? "Videoyu PiP penceresinde göster" : "Müzik uygulamasını aç");
        }
        private async Task OpenPictureInPictureAsync()
        {
            if (!CanOpenPictureInPicture) return;
            if (nativePip != null && nativePip.Focus(pictureInPicture.Current.Session)) return;
            CancelTrackSwipe();
            // Opening a video window must not leave an ordinary click latch behind.
            if (!panelState.Persistent) { pinned = false; collapse.Start(); }
            var session = media.Active;
            string track = media.TrackIdentity;
            bool sent = await pictureInPicture.OpenAsync(media.SourceId, media.Title, media.Artist);
            if (!closed && Equals(session, media.Active) && track == media.TrackIdentity && !sent)
            {
                mediaNotice.Text = "Video bağlantısı değişti. Tarayıcıdaki Morf eklentisinden yeniden açabilirsiniz.";
                mediaNotice.Visibility = Visibility.Visible;
            }
        }
        private string PictureInPictureStatus()
        {
            if (!settings.PictureInPicture) return "Kapalı · PiP bağlantısı çalışmıyor.";
            if (!string.IsNullOrEmpty(pipSetupFailure)) return pipSetupFailure;
            if (nativePip != null && !string.IsNullOrEmpty(nativePip.Failure)) return nativePip.Failure;
            if (pictureInPicture != null && !string.IsNullOrEmpty(pictureInPicture.Failure)) return pictureInPicture.Failure;
            if (pictureInPicture != null && pictureInPicture.Current != null) return "Morf PiP uzantısı bağlı";
            return "Morf PiP uzantısındaki “Morf ile bağla” ile eşleyin.";
        }
        private void RefreshPictureInPictureStatus()
        {
            if (settingsWindow != null) settingsWindow.RefreshPictureInPictureStatus();
        }
        private void SetupPictureInPicture()
        {
            if (!settings.PictureInPicture) return;
            ConfigurePictureInPicture();
            if (!pipRegistered && !string.IsNullOrEmpty(pipSetupFailure))
            {
                if (settingsWindow != null && settingsWindow.IsVisible) MessageBox.Show(settingsWindow, pipSetupFailure, "Morf · PiP");
                else MessageBox.Show(pipSetupFailure, "Morf · PiP");
                return;
            }
            if (PictureInPictureSetup.ShowDialog(settingsWindow, pipRegistered))
                PictureInPictureSetup.OpenExtensionPage();
        }
    }
}
