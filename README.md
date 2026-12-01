<p align="center"><img src="docs/logo.png" width="180" alt="DuckOut logo: three monkeys covering their eyes, ears and mouth"></p>

# DuckOut

A Windows tray utility for Microsoft Teams (new Teams, `ms-teams.exe`). Press one hotkey and your mic
mutes and your camera turns off. Five seconds later both come back exactly as they were.

> **Status: Phase 1 (discovery).** Only `--dump` works so far. The full README (config reference,
> how to re-run discovery after a Teams update, limits) lands in Phase 4.

## Why UI Automation

Teams has no supported API for "mute me and turn my camera off, then undo it":

- The local third-party app API (WebSocket on `localhost:8124`) was retired on June 30, 2026.
- Microsoft Graph / calling bots can mute you but can't unmute you, and can't touch your camera.
- TeamsJS `toggleIncomingClientAudio` controls your speaker, not your mic.

So DuckOut drives the Mic and Camera buttons in the Teams meeting window through Windows UI Automation.
It reads each button's state first and never toggles blind.

## Discovery dump

```powershell
.\DuckOut.exe --dump --label mic-on_cam-on | Out-Host
```

This writes `dump-<timestamp>-<label>.txt` (the meeting control bar's buttons with every state signal,
then the full UIA tree) and `dump-<timestamp>-<label>.controls.json` to `%LOCALAPPDATA%\DuckOut\dumps` (or `--out <dir>`). It only reads:
nothing is clicked and focus doesn't move. Run `DuckOut.exe --help` for options.

Dumps contain meeting titles and participant names. They're git-ignored; don't commit them.

## Build

```powershell
pwsh build\Publish.ps1 -SignScript <path to sign script>   # or set DUCKOUT_SIGN_SCRIPT
```

Runs the tests, publishes a single-file self-contained `artifacts\publish\win-x64\DuckOut.exe`, signs it
with Azure Artifact Signing through the external sign script, and fails unless the signature is `Valid`.
Without a sign script the build works, unsigned, with a warning.
