<p align="center">
  <img src="src/Widgates/Assets/Brand/morf-256.png" alt="Morf" width="80" />
</p>

<h1 align="center">Morf</h1>

<p align="center">A floating media island, per-app audio controls, a file shelf and an optional taskbar for Windows.</p>

<p align="center">
  <a href="README.tr.md">Türkçe</a> ·
  <a href="#getting-started">Getting started</a> ·
  <a href="docs/BUILDING.md">Build from source</a> ·
  <a href="docs/PLAN.md">Roadmap</a> ·
  <a href="LICENSE">MIT license</a>
</p>

Open Morf with **Ctrl + Alt + M** to control the current track, adjust application audio or copy local files between windows. The media island can float or dock to a screen edge. The optional **Taskbar Island** adds Start, Quick Settings, notifications and a calendar at the bottom of the screen.

**`0.3.3-preview`** · The public repository contains the source and build instructions. Binary release preparation is tracked in [release readiness](docs/RELEASING.md).

## A look at Morf

<table>
  <tr>
    <td align="center"><img src="docs/images/player-dark.png" alt="Dark floating island with media playback and volume controls" width="380" /></td>
    <td align="center"><img src="docs/images/mixer-dark.png" alt="Application audio mixer with separate vertical volume sliders" width="440" /></td>
  </tr>
  <tr>
    <td align="center">Dynamic Island</td>
    <td align="center">Application audio</td>
  </tr>
</table>

<p><img src="docs/images/player-capsule.png" alt="Compact Capsule at the screen edge with the current track title" width="210" /></p>

<details>
  <summary>Light theme and appearance settings</summary>
  <p><img src="docs/images/player-light.png" alt="Floating island in light mode" width="380" /></p>
  <p><img src="docs/images/settings-light.png" alt="Morf appearance settings in light mode" width="840" /></p>
</details>

The screenshots show the Turkish interface with demonstration data.

## Set up the taskbar

Open **Ayarlar → Görev Adası** and choose how you want the bottom edge to work.

| What you want | Settings to use |
| --- | --- |
| Keep the native Windows taskbar and see your status when it hides | Leave **Görev Adası** off. Enable automatic hiding in Windows and turn on **Windows görev çubuğu gizliyken durum özeti** in Morf. |
| Keep the bottom edge free when a window overlaps the Morf taskbar | Enable **Görev Adası** and choose **Akıllı gizleme**. Move the pointer to the bottom edge to reveal it. |
| Keep maximized windows above the Morf taskbar | Enable **Görev Adası** and choose **Çubuğa yer ayır**. |

The hidden status shows Wi-Fi signal or network type, time and battery. Each item adjusts its contrast to the background. It passes clicks through to the app beneath it and disappears when the taskbar returns or a full-screen app takes over.

Use the chevron on Taskbar Island to see hidden Windows tray icons. In Quick Settings, use the pencil button to reorder tiles.

<table>
  <tr>
    <td align="center"><img src="docs/images/taskbar-settings-dark.png" alt="Taskbar Island settings with the native Windows hidden-status switch above the Morf taskbar switch" width="480" /></td>
    <td align="center"><img src="docs/images/quick-settings-dark.png" alt="Morf Quick Settings with Wi-Fi, Bluetooth, display controls, brightness and volume" width="360" /></td>
  </tr>
  <tr><td align="center">Choose which taskbar to use</td><td align="center">Open Quick Settings from the taskbar</td></tr>
</table>

## Features

- **Media controls:** source selection, play/pause, previous/next, timeline seeking and supported shuffle/repeat controls. Playback stays in the original application.
- **Application audio:** separate volume and mute controls for Windows audio sessions, with output selection and live change notifications. Per-application output routing opens Windows settings.
- **Temporary file shelf:** drag local files and folders onto Morf, reorder or group them, then drag copies to another window or copy them for pasting. Originals stay where they are.
- **Windows notifications:** optional previews with application preferences, content visibility, readable text, swipe dismissal and source-application opening. WhatsApp chats are selected inside WhatsApp. Live notifications require the MSIX build and Windows permission.
- **Compact views:** capsule, thin line, automatic hiding and a floating island. An idle clock appears in supported visible modes.
- **Time tools:** countdown and stopwatch controls below the player, with a compact indicator. The stopwatch restores its saved elapsed time paused after reopening; countdowns last for the current app session.
- **Appearance and behavior:** light, dark and system themes, tintable Glass and Soft Glass, independent Liquid Glass levels, monitor selection and reduced-motion support.
- **Media handoff:** optional pausing of other sources and guarded return to music that Morf previously paused.
- **Browser picture-in-picture:** enable PiP in **Settings → Media and sound** and choose **Eklentiyi kur** to set up the local companion extension. Pick standard browser PiP, Morf's frameless click-to-toggle controls, or the advanced browser player. [Setup and supported flows](browser-extension/README.md)

The **Audio outputs** page shows the current Windows output first. Enable multi-output playback, then select additional devices to mirror it. Each mirrored stream follows the main output level until you adjust its slider. Turning off multi-output playback resets those overrides. Bluetooth delay, device clocks and protected/exclusive streams can affect playback. Physical speaker-plus-Bluetooth validation is still pending.

## Getting started

### Requirements

- Windows desktop. The Windows API baseline is **Windows 10 1809 / build 17763**; Windows 11 is the primary development environment. This does not establish support for every Windows edition or release.
- **Portable preview:** .NET Framework 4.8 and 64-bit PowerShell for building.
- **SDK build:** .NET 10 SDK to build, and a Windows version supported by the corresponding .NET Desktop Runtime.
- **Live notifications:** a trusted, signed MSIX package and explicit Windows notification access.

### Build and run

From the repository root, using PowerShell on Windows:

```powershell
dotnet build src/Widgates/Widgates.csproj -c Release
dotnet run --project src/Widgates/Widgates.csproj -c Release --no-build
```

To build the portable preview with Windows' .NET Framework compiler:

```powershell
.\scripts\Build-InboxPreview.ps1
.\artifacts\inbox-preview\WindowsWidgates.exe
```

See [building and packaging](docs/BUILDING.md) for checks, current-user installation and notification-enabled MSIX packaging.

> Earlier preview binaries triggered Kaspersky detections. These have not been established as false positives. Local builds and passing checks do not resolve antivirus findings; do not disable protection to run Morf. See [release readiness](docs/RELEASING.md).

### Everyday controls

| Action | Control |
| --- | --- |
| Open or collapse the panel | `Ctrl + Alt + M` |
| Open settings | Gear icon or right-click the island |
| Keep the panel open | Pin icon |
| Open the audio mixer | Vertical sliders icon |
| Open countdown or stopwatch | Clock icon in the media application launcher menu |
| Skip a track | Previous/next buttons, or swipe the expanded track area |
| Collapse the panel | `Esc` |
| Exit | Settings or the tray menu; confirmation is required |

Use **Ayarlar → Kısayollar** to assign playback, Settings and Taskbar Island shortcuts. Game and application hiding rules take priority over panel opening.

## Data and permissions

Morf runs as the current user. Preferences are stored under `%LOCALAPPDATA%\Morf`; the shelf and notification text are held in memory. The shelf contains up to **24 local paths** and is cleared on exit. Dropping a file does not move it. Clipboard contents change only when you request copying.

Stopwatch elapsed time is saved locally in `stopwatch.state`, including checkpoints while running. It restores paused; time while Morf is closed is not added. Reset clears the saved duration. Countdown state is held in memory.

The shelf rejects network paths, reparse points and some cloud placeholders. Missing or unsupported files are handled without executing them. Audio mirroring uses playback-output loopback in memory; it is not a microphone-recording feature and does not save audio files.

When notification previews are enabled, the packaged build can temporarily manage eligible Windows banner preferences and restore previous values on shutdown or when disabled. This integration depends on Windows settings behavior and has recovery limits. Read [privacy and Windows integration](docs/PRIVACY.md) before enabling it.

## Current limitations

- Media availability and supported commands depend on what the source application exposes to Windows. Browser tabs may share a session.
- The portable build cannot receive live Windows notifications. Notification previews do not provide quick replies or call controls.
- Transparent surfaces do not provide Apple-style background refraction or a guarantee of native blur.
- Multi-output synchronization, physical multi-monitor/DPI transitions and broader Windows compatibility need further device testing.
- Opt-in browser picture-in-picture is a development preview requiring a companion extension. See [scope and actual verification](docs/PICTURE-IN-PICTURE.md) and [setup](browser-extension/README.md); store distribution, broader browser/device support, desktop pinning and power validation remain open.

## Development

Morf uses **C#, WPF, Win32 and Windows media/Core Audio APIs**. No embedded web runtime is required.

```text
src/Widgates/            Application and embedded artwork
tests/Widgates.Checks/   Regression, layout and Windows integration checks
scripts/                Build, packaging and current-user installation tools
docs/                   Architecture, privacy, release guidance and screenshots
```

Start with [CONTRIBUTING.md](CONTRIBUTING.md) and [architecture](docs/ARCHITECTURE.md). Build output, local test reports and development archives belong in the ignored `artifacts/` directory.

## License

[MIT](LICENSE) · Copyright © 2026 Mustafa Günay.
