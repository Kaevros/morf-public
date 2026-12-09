# Screenshots

README images are captured from the current WPF interface using demonstration data. They do not contain private notifications, user file paths or a claim of live third-party playback.

Generate fresh captures on Windows:

```powershell
dotnet run --project tests/Widgates.Checks -c Release -- --native-mixer-visual artifacts/screenshots
```

Copy the matching PNGs into this directory:

| Generated file | Repository file |
| --- | --- |
| `player-island-Dark.png` | `player-dark.png` |
| `player-island-Light.png` | `player-light.png` |
| `player-capsule-Dark.png` | `player-capsule.png` |
| `mixer-Dark.png` | `mixer-dark.png` |
| `settings-Light.png` | `settings-light.png` |
| `taskbar-settings-Dark.png` | `taskbar-settings-dark.png` |
| `quick-settings-Dark.png` | `quick-settings-dark.png` |

This mode renders temporary windows with sample track, application, brightness and battery values. Inspect each image before publishing it.
