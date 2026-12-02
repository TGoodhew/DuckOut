<p align="center"><img src="docs/logo.png" width="180" alt="DuckOut logo: three monkeys covering their eyes, ears and mouth"></p>

# DuckOut

A Windows tray utility for Microsoft Teams. When something funny happens in a meeting, press **Pause**:
your mic mutes and your camera turns off at once. Five seconds later both come back exactly as they were,
so nobody sees or hears you laughing.

- Works with **new Teams** for Windows (`ms-teams.exe`) in the pop-out meeting window. It also searches the
  main window, so a meeting docked there should work too, but that hasn't been tested yet.
- Mutes in about **15–80 ms** from the key press; Teams confirms it within about 150 ms.
- Only turns off what is on, only restores what it turned off, and **never toggles blind**: if it can't
  read a button's state with confidence it leaves that device alone and tells you.
- Nothing to install and no admin rights: one signed `.exe`. It makes no network connections.

Tested with Teams 26304.1207.5384.858 on Windows 11.

## Contents

- [Installing](#installing)
  - [Requirements](#requirements) · [1. Download](#1-download) · [2. Check the signature](#2-check-the-signature)
    · [3. Put it in its own folder](#3-put-it-in-its-own-folder) · [4. First run](#4-first-run)
    · [5. Try it safely](#5-try-it-safely) · [6. Start with Windows](#6-start-with-windows)
  - [Updating](#updating) · [Uninstalling](#uninstalling)
- [Using it](#using-it)
- [What others see (limits)](#what-others-see-limits)
- [Why UI Automation](#why-ui-automation)
- [How it decides what to press](#how-it-decides-what-to-press)
- [Settings reference](#settings-reference)
- [Command line](#command-line)
- [When a Teams update breaks it](#when-a-teams-update-breaks-it)
- [Logs, dumps and privacy](#logs-dumps-and-privacy)
- [Troubleshooting](#troubleshooting)
- [Building](#building)
- [Contributing](#contributing) · [License](#license)

## Installing

DuckOut is a single file, `DuckOut.exe`. There's no installer and nothing needs admin rights: you put the
file in a folder of your own and run it. It writes only to your own profile, it adds nothing to the
registry, and removing it is just deleting two folders.

### Requirements

- **Windows 11, or Windows 10 version 2004 or later**, 64-bit (x64). Tested on Windows 11. Version 2004 is
  the first that can keep the countdown badge out of screen shares.
- **New Teams** for Windows: the one whose process is `ms-teams.exe`, installed from the Microsoft Store
  or by your organisation. Classic Teams, Teams in a browser and Teams Rooms aren't supported.
- **Teams in English.** The default settings read English button labels; see
  [What others see (limits)](#what-others-see-limits) for other languages.
- **Nothing else.** The .NET runtime is built into the exe, so you don't install .NET. The file is about
  112 MB for that reason.
- **A Pause key**, for the default hotkey. Many laptops hide it behind **Fn** or don't have one; you can
  pick another key after installing (see [Choosing a hotkey](#choosing-a-hotkey)).

### 1. Download

1. Open the **Releases** page: <https://github.com/TGoodhew/DuckOut/releases>. It's public, so you don't need
   a GitHub account.
2. Under the latest release (for example **DuckOut 1.0.0**), open **Assets** and download `DuckOut.exe`.
   It goes to your **Downloads** folder.
3. Leave the release page open: its notes list the file's **SHA-256** hash, which you'll check next.

Prefer to build it yourself? See [Building](#building). The result is the same file at
`artifacts\publish\win-x64\DuckOut.exe`.

### 2. Check the signature

Releases are signed with an Authenticode certificate for **The Schnauzer Group LLC**, through Microsoft's
Azure Artifact Signing. Check the signature before running the file. You can use Explorer or PowerShell.

**In Explorer:**

1. Right-click `DuckOut.exe` → **Properties** → **Digital Signatures** tab.
2. The list should show **The Schnauzer Group LLC** with digest algorithm **sha256** and a timestamp.
3. Select it → **Details**. The top should say **"This digital signature is OK."**

If there's no **Digital Signatures** tab, the file isn't signed. Don't run it; download it again.

**In PowerShell** (also checks the file is byte-for-byte the released one):

```powershell
cd $env:USERPROFILE\Downloads
Get-AuthenticodeSignature .\DuckOut.exe | Format-List Status, StatusMessage, SignerCertificate
Get-FileHash .\DuckOut.exe -Algorithm SHA256
```

- `Status` must be **Valid**, and the signer's subject must start with **CN=The Schnauzer Group LLC**.
- The hash must match the **SHA-256** in the release notes exactly. If it doesn't, delete the file and
  download it again.

### 3. Put it in its own folder

Give DuckOut a permanent home in your user profile. `%LOCALAPPDATA%\Programs` is Windows' standard place for
per-user programs: it needs no admin rights and isn't synced by OneDrive.

```powershell
$dir = "$env:LOCALAPPDATA\Programs\DuckOut"
New-Item -ItemType Directory -Force $dir | Out-Null
Move-Item "$env:USERPROFILE\Downloads\DuckOut.exe" $dir -Force
Unblock-File "$dir\DuckOut.exe"    # only after the signature check above
```

Or in Explorer: type `%LOCALAPPDATA%\Programs` in the address bar, create a folder called `DuckOut`, and
move `DuckOut.exe` into it.

**Why not just run it from Downloads?** Two reasons:

- **Start with Windows** creates a shortcut to the exact file you're running. If that file is in
  Downloads (or a build folder), cleaning that folder up breaks the shortcut.
- **Updating** is easiest when the exe always lives at the same path.

**About `Unblock-File`:** Windows marks downloaded files as coming from the internet. That makes
SmartScreen check the file when you open it. `Unblock-File` removes the mark. Skip it if you'd rather let
SmartScreen check the file. If SmartScreen then shows **"Windows protected your PC"**, select
**More info**. Confirm the publisher reads **The Schnauzer Group LLC**, then select **Run anyway**. A new
file version can trigger this until it has built up a download reputation.

### 4. First run

1. Double-click `%LOCALAPPDATA%\Programs\DuckOut\DuckOut.exe`. No window opens: DuckOut lives in the
   **system tray** (the icons by the clock).
2. A Windows notification says **"DuckOut is running — Press Pause to hide…"**.
3. Find the tray icon: a monkey on an indigo square. If you don't see it, click the **^** arrow by the clock;
   new icons start in the overflow area. To keep it visible, go to **Settings → Personalization → Taskbar
   → Other system tray icons** and turn **DuckOut** on, or drag the icon from the overflow onto the taskbar.
4. Right-click the icon to see the menu (described under [Using it](#using-it)).

On first run DuckOut creates its data folder, `%LOCALAPPDATA%\DuckOut`, which holds `appsettings.json` (your
settings), `logs\` and, if you run a discovery dump, `dumps\`.

**Notifications matter.** DuckOut's warnings, including the important "restore failed" one, arrive as
Windows notifications. If **Do not disturb** is on, Windows holds them back silently. While it's on, the
tray icon's tooltip still shows "CHECK TEAMS" after a failed restore, so hover over the icon if a meeting
seems off. Notification settings for DuckOut are under **Settings → System → Notifications**.

If you see **"Hotkey not available"**, another app already uses Pause: choose **Hotkey…** in the tray menu
and press a different key. **"DuckOut is already running"** (from the command line) means a copy is
already in the tray; only one runs at a time.

### 5. Try it safely

Before relying on it in a real meeting, check it with nobody watching:

1. In Teams, open **Calendar → Meet now → Start meeting**, with your mic and camera on.
2. **Check it can see the buttons** (read-only):
   ```powershell
   & "$env:LOCALAPPDATA\Programs\DuckOut\DuckOut.exe" --status | Out-Host
   ```
   You should see `Mic On ("Mute mic")` and `Camera On ("Turn camera off")`. *No Teams meeting found* or
   *Unknown* means something doesn't match your Teams; see [Troubleshooting](#troubleshooting).
3. **Optional dry run.** Exit DuckOut from the tray, then start it with:
   ```powershell
   & "$env:LOCALAPPDATA\Programs\DuckOut\DuckOut.exe" --dry-run
   ```
   Press **Pause**. The badge says **Dry run — 5** and nothing in Teams changes. **Open log** shows lines
   like `DRY RUN: would press the Mic button (On → Off)`. Exit it from the tray afterwards and start
   DuckOut normally.
4. **The real thing.** Press **Pause**. Teams' mic and camera buttons should switch off, the badge counts
   down, and after 5 seconds both come back.
5. Leave the meeting.

### 6. Start with Windows

To have DuckOut running whenever you sign in, right-click the tray icon and tick **Start with Windows**.

- This puts a shortcut, `DuckOut.lnk`, in your personal **Startup** folder, pointing at the exe you're
  running. To see it, type `shell:startup` in Explorer's address bar.
- Nothing goes in the registry. Unticking the item deletes the shortcut.
- It applies to your account only.
- If Windows' **Settings → Apps → Startup** page lists DuckOut as **Off**, Windows won't start it; turn it
  on there.

### Updating

Your settings and logs are kept; only the exe changes.

1. Download the new `DuckOut.exe` and check its signature and hash ([step 2](#2-check-the-signature)).
2. Right-click the tray icon → **Exit**. If you're hidden at that moment, DuckOut restores you first.
3. Replace the old file:
   ```powershell
   Move-Item "$env:USERPROFILE\Downloads\DuckOut.exe" "$env:LOCALAPPDATA\Programs\DuckOut\DuckOut.exe" -Force
   Unblock-File "$env:LOCALAPPDATA\Programs\DuckOut\DuckOut.exe"
   ```
   If Windows says the file is in use, DuckOut is still running: exit it from the tray first.
4. Start it again from the same path. **Start with Windows** keeps working because the path hasn't changed.

To see which version you have: right-click the exe → **Properties** → **Details** → **Product version**.

### Uninstalling

1. Right-click the tray icon. Untick **Start with Windows**, then choose **Exit**.
   (If DuckOut isn't running, delete `DuckOut.lnk` from `shell:startup` instead.)
2. Delete the program folder: `%LOCALAPPDATA%\Programs\DuckOut`.
3. Delete its data, unless you want to keep your settings: `%LOCALAPPDATA%\DuckOut` (settings, logs and
   dumps).

```powershell
Remove-Item "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\Startup\DuckOut.lnk" -ErrorAction SilentlyContinue
Remove-Item "$env:LOCALAPPDATA\Programs\DuckOut" -Recurse -Force
Remove-Item "$env:LOCALAPPDATA\DuckOut" -Recurse -Force
```

That's everything: DuckOut writes nothing anywhere else.
## Using it

**Press Pause** (or choose **Hide me now** in the tray menu):

1. DuckOut finds your meeting window and reads the Mic and Camera buttons.
2. Whatever is on gets turned off. A badge in the corner of your screen counts down: 🙈 **Hidden — 5**.
   The tray icon turns red with the monkey covering its eyes.
3. When the countdown ends, DuckOut turns back on what it turned off.

**Press Pause again while hidden** to restart the countdown and stay hidden longer (configurable: see
`RepeatPress`).

It stays out of your way:

- If you unmute yourself in Teams during the countdown, DuckOut leaves it on.
- If the meeting ends during the countdown, it cancels quietly.
- If your mic was already muted, it stays muted afterwards.
- The countdown badge never takes focus or clicks, and **doesn't appear in screen shares or recordings**.
- If pressing a Teams button pulls the Teams window to the front, DuckOut puts your previous window
  straight back, so your typing keeps going where it was going.
- Exiting DuckOut while hidden restores everything first.

### Tray menu

| Item | What it does |
|---|---|
| **Hide me now** | Same as the hotkey. |
| **Duration** | 3, 5 or 10 seconds. |
| **Devices** | Mic + Camera, Mic only, or Camera only. |
| **Hotkey…** | Press a new key or combination. Teams' own meeting shortcuts are refused (see below). |
| **Run discovery dump** | Writes a dump of the Teams window for fixing selectors; click the balloon to see the file. |
| **Open log** / **Open settings** | Opens today's log or `appsettings.json`. |
| **Start with Windows** | Adds or removes a shortcut in your Startup folder (no registry changes). |
| **Exit** | Restores anything hidden, then quits. |

Menu changes take effect at once and are saved to the settings file.

### Choosing a hotkey

Pause is the default because nothing in Teams or Windows uses it, it's one key you can hit without
looking, and pressing it by accident only hides you for a few seconds. On keyboards without Pause,
Scroll Lock or F13–F24 (on a macro pad) work well.

The Hotkey dialog refuses Teams' own meeting shortcuts, because if DuckOut weren't running the key would
do the Teams action instead. **Ctrl+Space** is the dangerous one: it's Teams' *hold to unmute*. Also
refused: Ctrl+Shift+M (mute), Ctrl+Shift+O (camera), Ctrl+Shift+H (**leave the meeting**), Ctrl+Shift+K
(raise hand) and Ctrl+Shift+E (share). F12 alone can't be used: Windows reserves it for the debugger.

### Messages

DuckOut never pops up a window on its own. It uses tray balloons:

| Balloon | Meaning |
|---|---|
| **No Teams meeting found** | No open Teams window has a mic or camera button. Nothing was changed. |
| **Nothing to hide** | Everything selected was already off. |
| **DuckOut couldn't hide everything** | A device's state couldn't be read, or a press failed. That device was left alone. |
| **Check Teams: restore failed** (red) | **Your mic may still be muted or your camera still off.** The tray tooltip stays on "CHECK TEAMS" until the next hide. |

## What others see (limits)

Be realistic about what this does:

- **Other people see it happen.** For those seconds your video tile switches to your avatar or initials,
  and a muted-mic icon appears next to your name. It looks like you briefly turned your camera off and
  muted, because that's exactly what happened.
- Turning the camera back on takes Teams about 0.1–0.3 s, so the restore isn't instant.
- **English Teams only, out of the box.** State is read from button labels such as "Mute mic". In another
  language DuckOut can't read the state, so it safely does nothing and warns you. You can add your
  language's labels in `Selectors` (see below).
- New Teams desktop only: not Teams in a browser, classic Teams, or Teams Rooms.
- The meeting window must exist. Minimised is fine. A meeting docked in the main window (the compact
  view you get when you go to Chat mid-meeting) hasn't been tested; if DuckOut says "No Teams meeting
  found" there, a `--dump` will show why.
- A Teams update can rename or restructure the buttons. DuckOut then warns rather than guessing; see
  [When a Teams update breaks it](#when-a-teams-update-breaks-it).

## Why UI Automation

Teams has no supported way for an app to mute you, turn your camera off, and then undo both:

- **The local third-party app API** (WebSocket on `localhost:8124`) was retired on June 30, 2026.
- **Microsoft Graph and calling bots** can mute you but can't unmute you, and can't touch your camera.
- **TeamsJS** `toggleIncomingClientAudio` controls your *speaker*, not your mic.

So DuckOut does what you would do: it finds the Mic and Camera buttons in the meeting window through
**Windows UI Automation** (via [FlaUI](https://github.com/FlaUI/FlaUI)), reads their state, and presses
them with UIA's InvokePattern. That needs no mouse movement or keyboard focus.

## How it decides what to press

New Teams is a WebView2 (Chromium) app. Its call buttons expose stable AutomationIds, but **no toggle
state**: no TogglePattern, no aria-pressed, no changed CSS class. The only reliable signal is the
button's label, which names the action it offers:

| Button | AutomationId | Device on | Device off |
|---|---|---|---|
| Mic | `microphone-button` | `Mute mic` | `Unmute mic` |
| Camera | `video-button` | `Turn camera off` | `Turn camera on` |

So "Mute mic" means your mic is **on**. These were found by dumping the UIA tree in all four mic/camera
combinations and comparing the dumps (see below).

The rules:

- A state counts only if the button is found, is enabled, supports Invoke, and its label matches
  **exactly one** of the On/Off patterns. Anything else is *Unknown*, and Unknown means no action.
- After pressing, DuckOut re-reads until the label flips (up to `ConfirmTimeoutMs`). If a press fails,
  it re-reads before trying again, so a press that did land isn't repeated.
- At restore, a device is pressed only if DuckOut turned it off **and** it still reads off, in the same
  meeting.

All UI Automation runs on one background thread, so a slow Teams never freezes the tray. The meeting
window and buttons are cached after the first lookup and re-found if they go stale. Every 15 seconds
DuckOut checks the meeting in the background, which keeps the cache and Teams' accessibility tree warm
so the first press is fast.

## Settings reference

Settings live in `%LOCALAPPDATA%\DuckOut\appsettings.json`. The file is created with defaults on first
run, and comments and trailing commas are allowed. Restart DuckOut after editing it by hand. If the file
has an error, DuckOut uses the built-in defaults, shows what's wrong, and **won't overwrite your file**.

```jsonc
{
  "Hotkey": "Pause",              // e.g. "Pause", "ScrollLock", "F13", "Ctrl+Alt+Shift+D"
  "DurationSeconds": 5,           // 1–60
  "Devices": "MicAndCamera",      // MicAndCamera | MicOnly | CameraOnly
  "RepeatPress": "Extend",        // pressed again while hidden: Extend | RestoreNow | Ignore
  "ShowOverlay": true,            // the countdown badge
  "OverlayCorner": "BottomRight", // TopLeft | TopRight | BottomLeft | BottomRight (on the screen with the mouse)
  "Teams": {
    "ProcessName": "ms-teams",    // without .exe
    "ConfirmTimeoutMs": 1500      // how long to wait for a button's label to flip (200–10000)
  },
  "Selectors": {
    "Mic": {
      "Matchers": [                                   // tried in order until one finds a button
        { "AutomationId": "microphone-button" },
        { "NameRegex": "^(Mute|Unmute) mic\\b" }
      ],
      "OnNameRegex":  "^Mute mic\\b",                 // label when the mic is ON
      "OffNameRegex": "^Unmute mic\\b"                // label when the mic is OFF
    },
    "Camera": {
      "Matchers": [
        { "AutomationId": "video-button" },
        { "NameRegex": "^Turn camera (on|off)\\b" }
      ],
      "OnNameRegex":  "^Turn camera off\\b",
      "OffNameRegex": "^Turn camera on\\b"
    }
  }
}
```

- Each matcher has **either** an `AutomationId` **or** a `NameRegex`, and only Buttons are matched.
- The regexes are case-insensitive .NET regular expressions. Remember to double the backslashes in JSON.
- If you only list one device under `Selectors`, the other keeps its defaults.

## Command line

| Command | What it does |
|---|---|
| `DuckOut.exe` | Runs in the tray. |
| `DuckOut.exe --dry-run` | Runs in the tray but never presses anything; logs `DRY RUN: would press…` and simulates the result, so the countdown and restore run as normal. The badge says "Dry run". |
| `DuckOut.exe --status` | Read-only: finds the meeting and prints each device's state and how long each read took. |
| `DuckOut.exe --dump [--label <text>] [--out <dir>] [--all] [--max-nodes <n>] [--process <name>]` | Read-only: writes a UI Automation dump of the meeting window. |
| `DuckOut.exe --overlay-demo` | Shows the countdown badge for 5 s, to check its corner. |
| `DuckOut.exe --help` | Usage. |

DuckOut is a windowed app, so in PowerShell pipe its output to make the shell wait for it and show the
result: `.\DuckOut.exe --status | Out-Host`.

Exit codes: 0 OK · 1 error · 2 no meeting found · 3 Teams not running · 4 DuckOut already running · 64 bad arguments.

Only one DuckOut runs at a time per signed-in user.

## When a Teams update breaks it

Signs: the **No Teams meeting found** balloon while you're in a meeting, or **Couldn't read your mic**.
DuckOut fails safe, so nothing gets toggled the wrong way. To fix it:

1. **Check what it sees.** In a meeting, run `.\DuckOut.exe --status | Out-Host`. *Button not found*
   means the AutomationId changed. *Unrecognised button name "…"* shows the new label.
2. **Dump the four states.** Start a Teams **Meet now** with only you in it, then run (setting each state
   in Teams first):
   ```powershell
   .\DuckOut.exe --dump --label mic-on_cam-on   | Out-Host
   .\DuckOut.exe --dump --label mic-off_cam-on  | Out-Host
   .\DuckOut.exe --dump --label mic-on_cam-off  | Out-Host
   .\DuckOut.exe --dump --label mic-off_cam-off | Out-Host
   ```
   The dumps go to `%LOCALAPPDATA%\DuckOut\dumps`. Give the camera a couple of seconds to start before
   dumping, or a "cam-on" dump can catch it still off.
3. **Compare them.** Each `.txt` starts with the meeting control bar's buttons and every state signal
   (Name, AutomationId, TogglePattern, MSAA state, aria properties, HelpText…). Find the mic and camera
   buttons and see what changes between the dumps. The `.controls.json` beside each dump has the same
   data in a diff-friendly form.
4. **Update `Selectors`** in `appsettings.json`: a new `AutomationId`, or new `OnNameRegex`/`OffNameRegex`
   patterns. Then restart DuckOut and check with `--status` and `--dry-run`.

If Teams ever exposes a real toggle state (TogglePattern), the dumps will show it under *ToggleState*.
That would be a more robust signal than the label, but it needs a code change.

## Logs, dumps and privacy

- **Logs:** `%LOCALAPPDATA%\DuckOut\logs\duckout-yyyyMMdd.log`. One file per day, kept for 14 days, rolled
  over at 5 MB. They record start-up and the settings in effect, every hotkey press, the states read,
  every press, the time from key press to press and to confirmation, focus changes, warnings and errors.
  They also include the **meeting window's title**, for example "Meeting with …".
- **Dumps** contain meeting titles and **participant names**. Don't share them casually, and never commit
  them (`.gitignore` excludes `dump-*`).
- DuckOut sends nothing anywhere: no telemetry, no network calls.

## Troubleshooting

| Problem | Try |
|---|---|
| "Hotkey not available" | Another app owns the key. Pick another with **Hotkey…**. |
| Pause doesn't work on a laptop | It may need Fn, or not exist: use Scroll Lock, F13–F24, or a combination. |
| "No Teams meeting found" in a meeting | Run `--status`. If the buttons aren't found, see [When a Teams update breaks it](#when-a-teams-update-breaks-it). |
| "Couldn't read your mic/camera" | Teams changed the label, or the button is disabled (e.g. the organiser disabled mics). See `--status`. |
| A device stays off after the countdown | Look for the red **restore failed** balloon and the log. Turn it on in Teams; then run a dump to see why. |
| The first press after starting Teams is slow | Teams builds its accessibility tree the first time a tool asks. DuckOut warms it every 15 s, so give it a moment. |
| The badge is in the wrong place | Set `OverlayCorner`; it appears on the screen with your mouse pointer. |

## Building

Requirements: Windows, the .NET 10 SDK (pinned in `global.json`), and PowerShell 7.

```powershell
dotnet test DuckOut.slnx                                    # 179 tests; warnings are errors
pwsh build\Publish.ps1 -SignScript <path to sign script>     # or set DUCKOUT_SIGN_SCRIPT
```

`Publish.ps1` runs the tests and publishes a self-contained, single-file
`artifacts\publish\win-x64\DuckOut.exe`. It then signs the exe (DuckOut's own binary only) with Azure
Artifact Signing through the external sign script, and fails unless `Get-AuthenticodeSignature` reports
`Valid`. The signing account and tools stay outside this repo. Without a sign script the build still
works, unsigned, with a warning. It refuses to run while DuckOut is running from the publish folder.

`build\Render-Logo.ps1` regenerates the logo and icons from SVG (it uses headless Microsoft Edge).

| Folder | Contents |
|---|---|
| `src/DuckOut/Core` | The hide/restore state machine (`HideCoordinator`), the `IMeetingControls` interface, dry run |
| `src/DuckOut/Uia` | The UI Automation implementation (`TeamsMeetingControls`) and the dump walker |
| `src/DuckOut/Config` | Settings, validation, selectors and state rules, hotkey parsing |
| `src/DuckOut/Tray` | Tray app, countdown badge, hotkey window and dialog, Startup shortcut |
| `src/DuckOut/Discovery` | `--dump`: finding the meeting window and writing the report |
| `tests/DuckOut.Tests` | Unit tests; the UIA layer is faked through `IMeetingControls` |

## Contributing

Bug reports and ideas are welcome as [GitHub issues](https://github.com/TGoodhew/DuckOut/issues). If DuckOut
stops working after a Teams update, the most useful report includes your Teams version (Teams →
Settings → About Teams) and the output of `DuckOut.exe --status`. Please **don't attach raw discovery
dumps**: they contain meeting titles and participant names. Copy just the mic and camera button entries.

DuckOut isn't affiliated with or endorsed by Microsoft. Microsoft Teams is a trademark of Microsoft
Corporation.

## License

[MIT](LICENSE) © 2026 The Schnauzer Group LLC.
