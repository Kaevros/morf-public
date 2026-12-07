# Taskbar Island, Fullscreen Sync & Quick Settings Notes — 0.3.3-preview

Updated 2026-12-07 on Windows build **26300.9974**, as a standard user. The automated layout checks use demonstration data.

## Implemented improvements

### Fullscreen and bottom work area
- **Akıllı gizleme** is the default. Görev Adası leaves the work area available, hides when the foreground window overlaps it, and reappears when the pointer pauses at the bottom edge.
- **Çubuğa yer ayır** asks Windows to keep a strip the height of Görev Adası outside the maximized window area. The reservation is released in fullscreen and when the feature is disabled.
- Fullscreen suppression hides the taskbar, its backdrop and the compact status. When replacement ends, recovery checks the Windows taskbar's visible area and can retry the shell transition after the settings toggle returns.
- The optional Windows status setting works with Morf's taskbar disabled. It observes Windows auto-hide and dismisses the compact status on the first visible taskbar position. In either mode, the click-through status shows connection, time and battery. Each item chooses a contrasting color from the nearby background and keeps its current color through small changes around the switching threshold.
- `DesktopPlacement.IsFullscreenBounds()` detects full-monitor windows (including captioned UWP/custom-chrome fullscreen windows when work area is reserved, plus `SHQueryUserNotificationState` `QUNS_BUSY` / `QUNS_RUNNING_D3D_FULL_SCREEN`) while rejecting normal maximized windows.

### Island and bottom bar synchronization
- `IslandWindow` synchronizes `TrackFullscreen`, `BottomBarActive` (so automatic top/bottom docking stays opposite the active bottom bar), display geometry changes, virtual desktop switches (`OnDesktopChanged` + `GlassBackdrop.ReassertDesktop`), theme surface changes (`ThemePalette.NotifySurfaceChanged`), and bidirectional system volume updates with `TaskbarIslandFeature`.
- Windowed game suppression hides the taskbar island cleanly without tearing down Windows taskbar replacement and causing Windows taskbar flashes.

### Windows taskbar independence and UI stability
- `WidgetSettings.TaskbarUseNativeFlyouts` now defaults to `false` so Morf uses its own independent WPF Start, Quick Settings, and Calendar/Notification panels without waking Windows XAML flyouts.
- `TaskbarAutoHideSession.OnShellObjectShow()` keeps `Shell_TrayWnd` hidden without silently calling `Disable()` on transient failures.
- `TaskbarIslandWindow`:
  - Removed the `IsKeyboardFocused` border trigger from `MakeButtonStyle()` in favor of a rounded keyboard-only `FocusVisualStyle` and focus clearing on window deactivation, eliminating the stuck blue rectangular focus frame after mouse clicks.
  - Fixed `lastActiveWindow` clearing on desktop clicks so clicking an inactive app restores/activates it instead of minimizing it.
  - Added a live volume status glyph with scroll-wheel volume control, filtered physical Ethernet + Wi-Fi detection (excluding virtual VMware/WSL/Hyper-V adapters), middle-click to open a new instance, bounded icon-load retry, and frozen battery brushes.
- `TaskbarStartMenuWindow` falls back to docked pins cleanly when `Export-StartLayout` is unavailable and hides the redundant toggle button if no pins exist.
- `TaskbarCalendarWindow` links directly to `ms-settings:notifications` and `ms-settings:quiethours` without invoking `Win+N`.
- Hidden tray icons use the pixels Explorer has composited for the visible overflow. Morf checks that each sampled cell still belongs to that overflow and retries icon reads once if a frame is incomplete. Explorer continues to provide the action identity and context menu.

### Quick Settings fixes
- Replaced fragile `Win+A` / UIAutomation actions with a balanced 12-tile (3×4) grid using native WinRT/Win32 providers and direct `ms-settings:` links, with active-state accent highlight (`TemplateBinding BorderBrush` in `SettingsWindow.Button` and `ThemePalette.AccentDark` background):
  - **Wi-Fi**: deduplicates identical SSIDs per adapter (`TaskbarWifi.Deduplicate`), fixes radio switch snap-back, and waits briefly for adapter power-up before scanning.
  - **Bluetooth**: loads paired devices first as interactive rows, then discovers nearby unpaired devices.
  - **Yayınla vs Yansıt**: separated into distinct Cast (`Ekran paylaşımı`) and Project (`Ekran modu` with live `QueryDisplayConfig` topology readout) views.
  - **Mobil etkin nokta**: uses `Windows.Networking.NetworkOperators.NetworkOperatorTetheringManager` with `ms-settings:network-mobilehotspot` fallback.
  - **Canlı alt yazı**: launches/closes `LiveCaptions.exe` directly.
  - **Accessibility** opens in-panel tools including Magnifier, On-Screen Keyboard, Narrator and Live Captions. On supported builds, the grid also offers the display color profile control.
  - **Sliders & footer**: dynamic mute/level speaker glyph, pending slider-edit cancellation on mute, desktop brightness unavailability tooltip, media-card visibility repositioning, `FocusVisualStyle` on sliders, and direct `ms-settings:quiethours` for Focus.

## Verification

| Check | Result | Notes |
| --- | --- | --- |
| `.NET 10 SDK` Release build (`src/Widgates/Widgates.csproj`) | Passed | 0 warnings, 0 errors |
| Inbox Preview build (`scripts/Build-InboxPreview.ps1`, `/warnaserror`) | Passed | Added `Windows.Networking.winmd` reference |
| `Widgates.Checks` build | Passed | 0 warnings, 0 errors |
| Default offscreen suite (`Widgates.Checks.exe`) | Passed | Exit 0 (`Junction fixture absent` unverified) |
| `--native-taskbar` | Passed | Exit 0, including focus-frame regression check |
| `--native-taskbar-panels` | Passed | Exit 0 (`Export-StartLayout` COM error reported as `UNVERIFIED`); rendered `quick-settings.png` and `notifications-calendar.png` visually inspected |
| Live Explorer hidden-icon read, Windows build 26300.9974 | 7 of 7 icons loaded | The previous build returned all seven entries without images. The corrected read restored the overflow's original visibility. |
| `--native-layout` | Passed | Exit 0 |

## Unverified manual scenarios
- Live desktop testing with Windows taskbar hidden across browser `F11` / YouTube fullscreen, exclusive/borderless games, physical multi-monitor hotplug, and physical Wi-Fi / Bluetooth / Mobile Hotspot toggling remains unverified.
