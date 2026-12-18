# Changelog

## 1.0.6 - 2026-12-18

- Harden Taskbar Island and capsule stability against transient WinRT network/brightness failures, sleep/lock resume, `Win+D` minimization and crash recovery so Windows taskbar visibility always restores cleanly.
- Fix intermittent hidden tray capture errors in smart-hide mode and keep the hidden-icon popup open while interacting with native icon context menus.
- Upgrade Morf Start Menu with topmost z-order above PiP windows, faster COM AppsFolder loading, persistent Start pins (`start-pins.txt`), drag/keyboard pin editing and Turkish case-insensitive search.
- Open interactive live DWM visual thumbnails when left-clicking multi-window taskbar icons (with minimized-window placeholders, multi-row scaling and close buttons).
- Simplify surface styles to **Liquid Glass** (3 presets + continuous `0%–100%` slider) and uniform hardware-blurred **Gradyan**; keep Settings locked to Dark Liquid Glass · Hafif Renkli, unify vector chevrons and card expanders, and fix horizontal row alignment across all Settings pages.
- Split the PiP browser extension into the standalone `morf-pip` repository (works without Morf) and upgrade Morf's optional native host (`com.morf.pip`) to Protocol v2 with theme/accent and bidirectional settings sync.

## 1.0.5 - 2026-12-16

- Refine track capsules, media notifications and screenshot previews.
- Improve hidden tray context menus, smart-hide edge behavior and standalone Windows-key handling when Taskbar Island is active.
- Expand Quick Settings controls for Bluetooth, display brightness and audio outputs, and improve Start power actions.

## 1.0.1 - 2026-12-12

- Show a track title and artwork in a capsule when thin-line or auto-hide mode is active.
- Keep hidden tray icons visible when the selected icon opens its context menu and target the Windows tray chevron directly.
- Make notifications more compact and show screenshot captures with a single short heading.
- Update the Windows installer and installation guide for the public release.

## 1.0.0 - 2026-12-11

- Refined settings, audio controls, taskbar panels and display handling.

## 0.3.3-preview maintenance — 2026-11-28

- Make PiP mode labels explicit: header-free standard video versus browser-headed Morf controls. Document the native border, control and video-transition limits instead of implying the advanced browser header can be removed.
- Keep advanced PiP open on pause/end and while waiting for a replacement video; rebind changed videos and source players inside the existing window.
- Preserve the selected connection during loading notifications and release it on actual document loss without polling.
- Add advanced PiP speed, volume, mute, repeat, optional automatic next and pause-on-close controls. Source-supported next/previous actions remain available in the player.
- Document extension refresh after an update and the remaining live-site/device verification limits in [the PiP report](docs/PICTURE-IN-PICTURE.md).
- Use the native Windows startup task for MSIX installations, replacing the ineffective virtualized, version-specific Run value. Read startup state asynchronously, honor Windows user/policy blocks, and keep first launch opt-in. Portable builds retain their current-user startup value.
- Record signed revision-20 installation and actual startup-task API checks in [startup validation](docs/STARTUP-VALIDATION.md); reboot/logon remains unverified.

## 0.3.3-preview maintenance — 2026-11-23

- Add the opt-in Chromium companion extension and bounded native messaging for browser-owned picture-in-picture. Standard video PiP is the default; the optional advanced player provides seeking, a timeline and source-supported controls.
- Route Chromium's actual origin-first native-host invocation before WPF and single-instance activation, preventing playback from incorrectly opening and latching the capsule.
- Guard YouTube watch-page metadata against recommendation preview artwork and retain exact linked browser/session checks.
- Keep the capsule usable while settings are open, clear stale swipe/click state, and limit virtual-desktop synchronization to relevant events and bounded transition retries.
- Simplify settings navigation, notification disclosures and local shortcut capture while retaining independent surface transparency preferences.
- Record real Brave/YouTube/native-transport verification and remaining device/runtime gaps in [the PiP report](docs/PICTURE-IN-PICTURE.md) and [the wider QA report](docs/QA-2026-11-23.md).

## 0.3.3-preview — 2026-11-20

- Make WhatsApp notification opening explicit and bounded: preserve the stable/Beta source, recognize the current Beta identity, and use exact package activation when registered-app opening is unavailable.
- Respect Windows access denial or cancellation without trying another launch API.
- Explain that a WhatsApp notification opens the application; selecting a specific chat remains inside WhatsApp. Notification text, names and phone-like strings are never converted into chat links or launch arguments.
- Add unit coverage for target selection, failed opening and untrusted identifiers, plus a native check of Morf's notification-click handler and the real WhatsApp window.

See [the WhatsApp assessment and validation](docs/WHATSAPP-033-VALIDATION.md). Direct conversation opening is not implemented because this integration does not expose a trusted conversation identifier or the original toast action.

## 0.3.2-preview — 2026-11-20

- Keep the complete media player, including transport and volume controls, above the file shelf. Adding files extends the panel below the existing player.
- Open registered desktop notification sources as well as packaged applications through Windows AppsFolder activation on an STA worker. Application paths and toast text remain excluded from launch targets.
- Apply themed scrollbars before notification content first overflows, including the Inbox build, while retaining native scrolling.
- Ignore late visibility/deactivation callbacks during shutdown instead of attempting to reopen a closing window.
- Add a reproducible friend-test ZIP with a signed `Kurulum.exe`, signed notification-capable MSIX, public certificate and installation instructions. Certificate trust and installation stay explicit Windows actions.

Validation and live-scenario limits are recorded in [the 0.3.2 report](docs/SHELF-NOTIFICATION-032-VALIDATION.md).

## 0.3.1-preview — 2026-11-16

- Keep the expanded hub open when the track changes. Opening the hub consumes the music preview and stops its old dismissal clock.
- Show other notifications inside the expanded hub while leaving the player visible. Continue displaying the compact capsule when the hub is closed.
- Remove repeated application names from visible notification titles and empty bodies, including Apple Music, Spotify, WhatsApp and Snipping Tool.
- Use matching Windows media artwork with the track title, artist and available album. Fall back to the application icon when artwork is unavailable.
- Reject stale artwork after source, track identity or album changes, and merge rapid matched music updates without discarding other applications' pending notifications.
- Hide notification text and artwork together when content privacy is enabled.
- Refine notification spacing, image size, long-text wrapping and corners in both themes.

WhatsApp sender photos remain unavailable through the current documented Windows notification-listener API; the application icon is used. Live notifications require the MSIX build and Windows permission. The portable preview does not receive live Windows notifications.

See [notification validation](docs/NOTIFICATION-REFINEMENT-VALIDATION.md) for automated results and outstanding live scenarios.
