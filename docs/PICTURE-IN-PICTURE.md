# Picture-in-picture preview

> **Standalone Extension (`morf-pip`):** The Manifest V3 browser extension now lives in its own Chrome Web Store-ready repository (`morf-pip`) and works 100% standalone without Morf Desktop installed. Morf registers the optional per-user native messaging host (`com.morf.pip`) and speaks Protocol v2 (backward-compatible with v1) so installing Morf unlocks capsule artwork PiP activation, theme/accent sync, bidirectional seek/mode sync, and frameless DWM native video mode — with automatic graceful fallback if Morf exits.

Three player modes are available in Morf's media settings; changes apply on the next opening:

- **Başlıksız · Standart video** remains the default. The browser owns this window and its hover controls.
- **Çerçevesiz · Tıklayınca denetimler** uses a Morf-owned WPF window. Hover leaves the video unobscured. Clicking the video toggles a small transport strip without changing playback. It also hides after three seconds, on focus loss, or with Escape. Control interaction extends the deadline, and timeline dragging suspends it until release. Dragging the video moves the window. The strip includes source-supported previous/next, configured seeking, play/pause, mute, timeline, return and close.
- **Tarayıcı başlıklı · Morf denetimleri** retains the browser-owned advanced window, including its compulsory Document PiP origin header and session settings menu.

Native mode uses public DWM thumbnails to composite the existing browser video, without a second decoder, frame readback or rendering loop. The source is a Document PiP window containing an extension-owned, session-marked video surface. UI Automation must identify that exact surface in the launching browser process before attachment. The source remains alive off the virtual desktop while attached; its original placement is restored on normal detach/failure. Browser window styles and chrome are not modified. If attachment is unavailable, the browser window stays usable with its existing controls. DRM, browser accessibility restrictions and wide device compatibility are not established by the fixture checks below.

PiP is opt-in. Standard video PiP is the default, without Document PiP's gray origin header; controls are provided by the browser. The optional advanced player retains ten-second seeking including YouTube, optional 5/15-second seeking, play/pause, a seekable-range-clamped timeline, source-supported previous/next, return to tab and pause-on-close. Changing player mode applies on the next opening. Capsule artwork routes only to an explicitly linked matching browser/title/artist. Spotify and track swipes retain their existing behavior.

The application remains WPF/Win32/Windows media sessions, without WebView, screen recording or video decoding. The companion is a Manifest V3 Chromium extension. The browser owns the standard and advanced source windows; the Document PiP origin header cannot be removed with CSS or its supported options. The extension adds inline controls on YouTube and Netflix players with recognized control containers. Playback events in the active tab establish the link. Other HTTPS sites use the extension action or shortcut. Opening an unlinked inline player requires the host's enabled confirmation.

YouTube's watch-page metadata guard runs in the page's MAIN world before site metadata is published. It requires agreement between the current `/watch?v=` ID and the main player's video data. Recommendation metadata cannot replace an accepted main-video object. When repairing an initial preview it uses artwork for the main video ID, never the preview's artwork. Navigation, empty metadata and advertisements retain their normal paths. There is no timer, background request, or playback command in this guard; it also works while the bounded main player is in advanced PiP. It depends on YouTube's player data API and may need adjustment if the site changes.

The capsule can invoke the linked player's accessible inline button after an explicit artwork click. The lookup requires matching media metadata, the launching browser process and a per-session accessibility ID. If invocation fails, the extension can offer the source-tab button.

Advanced YouTube PiP moves its bounded `#movie_player` subtree to retain the controller/video relationship. Moving only its video paused live playback during verification. Other sites move the original video, with a placeholder and inline-style restoration. Standard PiP leaves the source DOM intact. Advanced PiP stays open on pause/end and rebinds replacement videos/players within the selected containers, aborting old video listeners and retiring old playback. It waits with disabled media controls if no replacement exists yet. Site adapters are packaged code, never remote selectors. Standard PiP's leave event does not identify the browser's close-versus-return action; Morf pauses on either exit. Advanced PiP's explicit return action preserves playback.

The advanced player's settings menu controls speed, volume, mute, repeat, opt-in automatic next on end, and pause-on-close (default on). These choices last for the current PiP session; no browser storage permission or preference write was added. Replacement videos expose their own playback values. Repeat and automatic next are mutually exclusive. Automatic next uses only an available packaged site action, after the site's synchronous end handler has had a chance to change the source. Full source-document navigation/closure, explicit return/close, feature disable and host disconnection still end the session. Document PiP cannot outlive its opener: [Chrome documentation](https://developer.chrome.com/docs/web-platform/document-picture-in-picture). Standard video PiP remains browser-managed and cannot guarantee continuity across video-element replacement.

Loading notifications no longer dispose the selected connection. The source's `pagehide` closes it on actual navigation; on load completion a single document-scoped acknowledgement also releases a connection whose unloading message was lost. This is event-driven, without a heartbeat or navigation polling.

## Boundaries

Enable PiP in media settings and select **Eklentiyi kur** to open the browser picker for local installation. Store confirmation requires a published listing. On Windows, Morf listens for move/resize completion in the launching browser process during an open PiP session. It checks the window's session-specific UI Automation marker before snapping it inside the nearest monitor's working area. Physical multi-monitor placement remains unverified. All-desktop pinning is still a Task View action.

On YouTube the two video navigation buttons can also use playlist neighbors, a previous same-origin watch entry, or a suggested video. A manual ad-skip button invokes YouTube's own available skip control. There is no Premium entitlement integration.

`PictureInPictureRegistration` exports embedded extension files and current-user host registrations only when enabled in a real Morf instance. It does not install extensions, change browser policy, elevate or publish. Chromium launches the registered executable with the extension origin as its first argument and an optional `--parent-window` argument. This real browser invocation, as well as the diagnostic `--pip-native-host <origin>` form, enters the native host before WPF or single-instance activation. Rejected extension origins and unknown command-line arguments fail closed without opening the capsule. Traffic is framed UTF-8 JSON capped at 8192 bytes before allocation, with version/type/direction/token/metadata validation. IPC uses a current-user-restricted, per-user/per-logon-session pipe. Content-script messages are checked for extension identity, selected tab, top frame, origin and token.

Disabling disposes the pipe. Browser cleanup removes listeners/observers/temporary DOM and pauses/closes PiP. The host exits on disconnect. Handshake/write deadlines are bounded and canceled. There is no idle timer, automatic reconnection, heartbeat or recurring capture. Unchanged settings do not transmit configuration; `timeupdate` updates progress without querying site capabilities or rewriting titles.

On explicit host startup, one public Toolhelp snapshot identifies the launching browser by exact executable name. This distinguishes Chromium variants such as Brave even when their user agents say Chrome, without a recurring process watcher. Denied/unknown caller lookup retains the conservative extension hint; artwork remains subject to exact source/metadata matching.

This is not a zero-vulnerability claim or independent security audit. Same-user native malware remains outside this boundary. Store signing/identities and updates require owner-controlled release work.

## Native click-only controls verification — 2026-11-29

Windows build **26300.9974**, .NET SDK **10.0.403**, Brave **158.0.8127.92**, isolated Chromium **151.0.7922.34**:

| Check | Actual result |
| --- | --- |
| .NET 10 build / standard checks | Passed, zero warnings/errors; **448 checks**. |
| Inbox build / standard checks | Passed independently; **448 checks**. |
| Offline extension checks | **18 passed**, including selected-session commands, bounded playback state and retaining an open native window when changing the next-opening mode. |
| Chromium browser fixtures | **54 passed**; Native Messaging simulated. Includes native video-only surface, mute/play commands, fallback, original YouTube next action, source replacement/close, and standard PiP handoff after activation expires. |
| .NET native WPF/DWM | **10 passed** with a real marked source window and generated looping VP8. Frame count advanced during the test. |
| Inbox native WPF/DWM | **10 passed** independently; same source decoder kept playing. |
| Native control visuals | Own-window screenshots inspected: no origin strip or whole-video darkening, centered rounded transport strip and timeline. |
| Signed revision 22 | ZIP/MSIX signatures and allowlists verified; Desktop ZIP/MSIX hashes match the new package. Installed version/status and EXE payload match were verified. Live native-mode transport remains pending correction of the local preference migration. |

Native tests use programmatic WPF routed input and focus a separate test-owned window. They verify first-click-without-pause, no hover reveal, three-second auto-hide with timer stopped afterward, interaction extending visibility, outside focus hiding controls, explicit play command, source-placement restoration and close cleanup. One later Inbox sequence failed the extended-visibility assertion; the exact repeat passed all ten checks on both runtimes. External focus and timing sensitivity remain a test limitation; no root cause was established. These checks do not establish physical pointer input, every browser/DRM source, multi-monitor/DPI or crash recovery. Evidence: `artifacts/pip-local-build-checks.log`, `pip-local-offline-checks.log`, `pip-local-browser-checks.log`, `pip-native-window-checks{,-retry}.log`, `pip-native-{net,inbox}/` and `pip-update-0.3.3.22/`.

Reproduce the DWM checks after generating the fixture with `tests/pip/browser-check.cjs` and building both checks executables: set `MORF_PLAYWRIGHT_MODULE` and an installed `MORF_CHROMIUM_EXECUTABLE`, then run `node tests/pip/native-window-check.cjs`. Owner settings and profiles are not used. Existing unpacked extensions and video tabs must be reloaded after updating embedded extension assets; extension version is **0.3.2**.

## Continuity and controls verification — 2026-11-28

### Header-free selection and installed revision 21

On the same Windows build, signed **0.3.3.21** was installed after normal app exit. The installed EXE matched the signed payload and the running app used that package. `PictureInPictureAdvanced=False` selected standard video PiP; saved settings matched the intended change after launch, theme stayed unchanged and the native Windows startup preference stayed enabled. Desktop setup ZIP/MSIX hashes matched the revision-21 artifacts. SDK and Inbox standard suites each passed **442 checks**; offline extension checks passed **17**.

Installed Brave **158.0.8127.92**, the unchanged MV3 extension, real registered native executable and running revision-21 Morf passed **9 checks** on live YouTube (`aqz-KE-bpKQ`) in a disposable browser profile. The host's standard-PiP preference reached the extension; a trusted click opened native video PiP, playback advanced, no Document PiP window was created, and close paused playback/released the native connection. Native Messaging was not simulated and the host manifest was not replaced. Evidence: `artifacts/pip-update-0.3.3.21/installed-verification.json` and `brave-native-header-free.log`. This verifies standard-mode routing and live playback, not removal of the browser's thin native border or wider device compatibility.

### Earlier isolated checks

Windows build **26300.9974** (26H2), .NET SDK **10.0.403**, isolated Chromium **151.0.7922.34**. This earlier test run did not change the installed app, registry registration, owner browser profile or saved preference, or publish a package.

| Check | Actual result |
| --- | --- |
| .NET 10 product build | Passed, zero warnings/errors; `artifacts/pip-continuity-net10-build.log`. |
| Inbox product build | Passed via `Check-InboxPreview.ps1`; executable in `artifacts/pip-continuity-inbox`. |
| .NET 10 standard suite | **430 passed**, programmatic WPF checks, no real media application; `artifacts/pip-continuity-checks-net10.log`. |
| Inbox standard suite | **431 passed**, separately run; `artifacts/pip-continuity-inbox.log`. |
| Offline browser extension suite | **17 passed**, `node --test tests/pip/*.test.cjs`; `artifacts/pip-continuity-extension.log`. |
| Headless browser scenarios | **40 passed**, generated VP8 video and a YouTube-shaped local fixture, Native Messaging simulated; `artifacts/pip-continuity-browser.log`. Covers pause/end continuity, missing-video wait, replacement before opening, video-element and whole-player replacement, current-controller next/previous, real end-event auto-next, menu speed/volume/mute/repeat/close options, small-window scrolling and resource cleanup. |
| Visible-browser scenario | Fixture setup failed with `DEMUXER_ERROR_COULD_NOT_OPEN`, before product PiP testing; `artifacts/pip-continuity-browser-headed.log`. Visible-browser playback and these new controls on live YouTube/Netflix are **unverified** for this change. |

The loading-notification regression failed before the worker fix. The new video-replacement browser scenario also failed against an untouched `HEAD` copy of the old content script because the controls still targeted the retired element (`artifacts/pip-continuity-baseline.log`), then passed with the fix. Settings screenshot inspected at `artifacts/pip-browser-checks/pip-settings.png`; these headless fixture checks do not establish live-site, installed-native-transport, DRM or physical-device compatibility.

## Verification — 2026-11-22

Windows 11 Home Single Language **10.0.26300 / build 26300**; Chrome for Testing **151.0.7922.34**, isolated profiles; generated VP8 video and public YouTube Big Buck Bunny (`aqz-KE-bpKQ`). Tests did not change the owner's profiles, saved preferences, startup registration or installed Morf.

| Check | Scope |
| --- | --- |
| .NET 10 product build | `dotnet build src/Widgates/Widgates.csproj -c Release -o artifacts/pip-net10`; zero warnings/errors. |
| Inbox product build | `scripts/Build-InboxPreview.ps1 -OutputDirectory artifacts/pip-inbox`; warnings treated as errors. |
| .NET 10 standard suite | **428 passed**. Settings/defaults, Spotify exclusions, exact metadata matching, bounds/type/token validation, malformed handshake recovery, real IPC, actual WPF artwork click and disabled cleanup. `artifacts/pip-net10-checks.log`. |
| Inbox standard suite | **429 passed**, same PiP coverage. `artifacts/pip-inbox-checks.log`. |
| .NET 10 native layout / settings | **26 / 58 passed**, separately run. Programmatic WPF geometry/menu scenarios; no saved preference or media-command changes. |
| Inbox native layout / settings | **26 / 58 passed**, separately run; process exit confirmed. |
| Offline extension checks | **11 passed**. `node --test tests/pip/extension.test.cjs`: permissions, no idle work, disabled rejection, tab/token/origin checks, seek bounds, SPA/navigation cleanup. |
| Actual host executables, each runtime | `tests/pip/native-host-check.cjs`: bidirectional framed traffic without WPF startup; oversize message rejection and process exit. No registry change. |
| Generated-video browser checks | **18 passed**, headed Chromium. Real Document PiP, playback, resize/layout, ten-second labels, stale-token rejection, live setting update, pause/restoration on close, return without pause and disconnect cleanup. Includes a local YouTube-shaped fixture invoking available original previous/next controller buttons and restoring the bounded player. Native Messaging simulated. |
| Loaded extension + live YouTube | Real extension action/activeTab/isolated-world injection, advancing live playback, ten-second forward seek, native-command focus of existing PiP, close/pause/restoration. Native Messaging simulated in the test copy, not shipped source. |

The native host and browser integration are tested separately. A store-installed extension connected to installed packaged Morf through registry registration is **unverified**. Physical keyboard shortcut/conflicts, corner dragging, DPI/multiple monitors, Task View listing/pinning and virtual-desktop transition continuity are **unverified**. No undocumented desktop COM interfaces are used.

Netflix/DRM, native-browser fallback, Firefox, Edge/Brave/Opera/Vivaldi device compatibility, captions and source-supported previous/next transitions are **unverified**. The selected live YouTube fixture did not expose a usable next-video action. Builds and functional checks are not CPU/GPU/power/battery benchmarks; disabled lifecycle is checked structurally and through IPC/process exit.

## Browser checks

### Real native transport regression — 2026-11-23 / package revision 17

The revision-16 program only recognized the diagnostic switch. A real browser's origin-first invocation therefore reached the ordinary single-instance activation path, opened/latch-pinned the capsule on playback, and exited without a native response. Earlier browser checks replaced Native Messaging and the separate host check supplied the diagnostic switch, so neither reproduced the actual invocation. `tests/pip/entrypoint-check.cjs` first failed against installed revision 16 (exit 0, no native output), then passed against both corrected builds and the exact revision-17 payload.

On Windows build **26300**, .NET SDK **10.0.403**, installed Brave **1.100.58 / Chromium 158.0.8127.42**:

- .NET 10 product build: passed with zero warnings/errors; **430 standard checks passed**.
- Inbox product build: passed; **431 standard checks passed**.
- Offline extension checks: **16 passed**.
- Exact origin-first native launches: **3 checks passed for each runtime and the packaged payload**, connected to the real running Morf listener. Unknown extension origin rejection and legacy diagnostic compatibility were checked separately.
- Installed Brave, original MV3 extension, real native executable, actual named pipe and running Morf: **9 checks passed** for a generated HTTPS fixture, and **9 passed on live YouTube** (`aqz-KE-bpKQ`). No Native Messaging stub/configuration replacement was used. Standard PiP opened from the trusted inline button, playback advanced, and close paused playback/released the port. The actual signed revision-17 payload repeated all **9 live-YouTube checks**.

The real-native browser wrapper uses a disposable Brave profile. It temporarily points the existing per-user native manifest to the tested repository payload and restores its exact original text in `finally`, unless changed independently. It does not modify the owner's Brave profile or browser policies. Tests use the running Morf bridge; installed-revision verification after restart remains a separate check. The signed MSIX was staged with deferred registration, and the staged EXE hash matched the tested package payload. Event 658 confirmed that revision 17 waits for the running revision 16 to exit normally. Settings/theme hashes were unchanged at staging.

Evidence: `artifacts/brave-entrypoint-before.log`, `brave-entrypoint-net10.log`, `brave-entrypoint-inbox.log`, `brave-entrypoint-package.log`, `brave-real-native.log`, `brave-real-native-youtube.log`, `brave-real-native-package-youtube.log`, `brave-fix-checks-net10.log`, `brave-fix-checks-inbox.log`, and `brave-update-0.3.3.17/status.json`.

The earlier physical-desktop/DPI/device gaps and revision-16 inbox settings-test shutdown/timing observations in [the wider QA report](QA-2026-11-23.md) remain open; this focused fix changes launch routing only.

Use an installed Playwright package and matching Chrome for Testing, outside product dependencies:

```powershell
$env:MORF_PLAYWRIGHT_MODULE = '<installed playwright module directory>'
$env:MORF_CHROMIUM_EXECUTABLE = '<Chrome for Testing chrome.exe>'
node tests/pip/browser-check.cjs
$env:MORF_HEADED = '1'
node tests/pip/loaded-extension-check.cjs
$env:MORF_PIP_LIVE_URL = 'https://www.youtube.com/watch?v=aqz-KE-bpKQ'
node tests/pip/loaded-extension-check.cjs
```

The loaded-extension check uses a test-only native stub and extension-debugging switch in an isolated fresh profile to invoke the actual extension action with CDP. These are not included in exported product assets. Artifacts stay under ignored `artifacts/`. Actual-host checks require `MORF_NATIVE_EXE`, `MORF_TEST_USER_SID` and `MORF_TEST_SESSION_ID`; they temporarily create the default PiP pipe and must not run while an installed Morf PiP listener is active.
