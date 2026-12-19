---
name: voice-hotkey-guide
description: >-
  Check status, inspect logs, run a read-only UI Automation probe, or change
  custom shortcuts for the Voice Mode Hotkey Windows sidecar plugin. Use when
  the user asks about the Voice mode hotkey shortcut, troubleshooting, or
  changing the keybinding.
---

# Voice Mode Hotkey Guide

The `voice-mode-hotkey` plugin bundles a minimal, headless Windows Sidecar
(`sidecars/hotkey-listener/launch.ps1`) that compiles `VoiceHotkeySidecar.cs`
on first run using the built-in .NET Framework 4.x `csc.exe`, watches
`hotkey.cfg` for live hot-reload (~2 seconds), and toggles Antigravity Voice
mode via Windows UI Automation (`InvokePattern`) only while an Antigravity
desktop window is focused.

## Key Locations

- **Installed plugin directory**: `%USERPROFILE%\.gemini\config\plugins\voice-mode-hotkey\`
- **Portable launcher**: `%USERPROFILE%\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1`
- **C# source**: `%USERPROFILE%\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\VoiceHotkeySidecar.cs`
- **Hotkey override file**: `%USERPROFILE%\.gemini\antigravity\sidecar_data\voice-mode-hotkey\hotkey-listener\data\hotkey.cfg`
- **Sidecar logs**: `%USERPROFILE%\.gemini\antigravity\sidecar_data\voice-mode-hotkey\hotkey-listener\logs\`

## Common Tasks

1. **Change the hotkey (live hot-reload, no restart needed)**:
   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --set-hotkey "Alt+V"
   ```
2. **Check the current active hotkey**:
   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --get-hotkey
   ```
3. **Reset to plugin default (`Ctrl+Alt+V`)**:
   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --reset-hotkey
   ```
4. **Read-only UIA probe (does not click any button)**:
   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --probe
   ```
5. **Test hotkey syntax and availability**:
   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\.gemini\config\plugins\voice-mode-hotkey\sidecars\hotkey-listener\launch.ps1" --test-hotkey "Alt+V"
   ```
6. **Inspect logs**: Check the newest file inside `%USERPROFILE%\.gemini\antigravity\sidecar_data\voice-mode-hotkey\hotkey-listener\logs\`.
