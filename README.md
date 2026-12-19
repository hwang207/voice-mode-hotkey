# Voice Mode Hotkey

Toggle Windows desktop **Antigravity Voice mode** on and off with a customizable keyboard shortcut (default: **`Ctrl+Alt+V`**).

## Highlights

- **Runs alongside Antigravity**: Bundled as a global plugin Sidecar — starts when Antigravity starts and exits cleanly when Antigravity closes or the plugin is disabled. No Windows startup items, registry edits, or Task Scheduler entries.
- **Focus-scoped zero conflicts**: Dynamically registers the hotkey only while an Antigravity window has foreground focus, and immediately unregisters it when you switch to another app.
- **Live hot-reload via CLI**: Change your shortcut anytime with a single command (or by asking Antigravity in chat/voice) — the running listener picks it up automatically within ~2 seconds with no restart required.
- **Resolution & DPI independent**: Uses Windows UI Automation (`InvokePattern`) to locate the **Start Voice mode** / **End Voice mode** button semantically, so moving or resizing windows, multi-monitor setups, or DPI scaling never break it.
- **Portable & source-first**: Ships pure C# source (`VoiceHotkeySidecar.cs`) with no precompiled `.exe` binaries and no hardcoded user paths. On first run, `launch.ps1` compiles it using Windows' built-in .NET Framework 4.x `csc.exe` and caches the binary by SHA-256 hash.

## Requirements

- Windows 10 / 11 (`.NET Framework 4.x` built into Windows)
- Antigravity App (desktop)
  - Note: Antigravity CLI already has built-in **`F6`** support for live voice mode.

## Installation

### Option 1: Git Clone (Recommended)

```powershell
git clone https://github.com/hwang207/voice-mode-hotkey.git "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey"
```

### Option 2: Antigravity CLI

```powershell
agy plugin install https://github.com/hwang207/voice-mode-hotkey
```

### Option 3: Release Archive

Download `voice-mode-hotkey-v1.0.0.zip` from [GitHub Releases](https://github.com/hwang207/voice-mode-hotkey/releases/latest) and extract the `voice-mode-hotkey` folder into:

```text
%USERPROFILE%\.gemini\config\plugins\voice-mode-hotkey
```

Then open **Plugins > Installed** in the Antigravity App, find **Voice Mode Hotkey**, click **Enable**, and confirm the default shortcut (`Ctrl+Alt+V`).

## Changing the Hotkey (CLI)

You can ask Antigravity directly (for example: *"Change voice mode hotkey to Alt+V"*), or run these commands in PowerShell. Changes hot-reload automatically within ~2 seconds with no restart needed.

**Set a new hotkey:**

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --set-hotkey "Alt+V"
```

**Check the current active hotkey:**

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --get-hotkey
```

**Reset to the plugin default (`Ctrl+Alt+V`):**

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --reset-hotkey
```

Supported modifiers: `Ctrl`, `Alt`, `Shift`, `Win` (including `Left Alt`, `LAlt`, `Right Alt`, `RAlt`, `Left Ctrl`, `Left Shift`, `Left Win`). Supported keys: `A–Z`, `0–9`, `F1–F24`, `Pause`, `ScrollLock`, `Insert` (standalone allowed for all of those), plus `Space`, `Tab`, `Enter`, `` ` ``, `-`, `=`.

## Tip: Using the Windows Copilot Key

On Windows 11 PCs, the hardware Copilot key sends **`Win+Shift+F23`**, which Windows reserves at the OS level so direct hotkey registration fails. If you use **Microsoft PowerToys Keyboard Manager**, you can add an **App-specific shortcut** targeting **`Antigravity.exe`** that remaps `Win+Shift+F23` to your active Voice Mode hotkey (e.g., `Alt+V` or `Ctrl+Alt+V`). That way, pressing the Copilot key toggles Voice mode inside Antigravity while keeping your global Copilot key mapping everywhere else.

## Troubleshooting

Run a read-only UI Automation probe (does not click any button):

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --probe
```

Test whether a shortcut syntax is valid and available in Windows:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --test-hotkey "Alt+V"
```

Validate shortcut syntax without registering it:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --validate-hotkey "Alt+V"
```

Logs and the `hotkey.cfg` override file are stored under:
`%USERPROFILE%\.gemini\antigravity\sidecar_data\voice-mode-hotkey\hotkey-listener\`

## Notes

- To **start** Voice mode, the Antigravity message box must be empty (the **Start Voice mode** button only appears when the composer is empty).
- To publish updates or submit to the official Antigravity Marketplace, run `agy plugin validate --strict .` and submit through the official Marketplace partner intake form.

## License

MIT — see [LICENSE](./LICENSE).
