# How to Use

The full user guide for **Desktop Pet with dotnet 11**. For a quick start, see the [README](../README.md).

- [1. Requirements](#1-requirements)
- [2. Install and build](#2-install-and-build)
- [3. Get a Gemini API key](#3-get-a-gemini-api-key)
- [4. Run the pet](#4-run-the-pet)
- [5. Talking to your pet](#5-talking-to-your-pet)
- [6. Moving and walking](#6-moving-and-walking)
- [7. The right-click menu](#7-the-right-click-menu)
- [8. Demo mode](#8-demo-mode)
- [9. Choosing the brain, model and skin](#9-choosing-the-brain-model-and-skin)
- [10. Changing the bubble font](#10-changing-the-bubble-font)
- [11. Changing the voice](#11-changing-the-voice)
- [12. Building a standalone exe](#12-building-a-standalone-exe)
- [13. Troubleshooting](#13-troubleshooting)
- [14. Privacy](#14-privacy)
- [15. Live demo checklist](#15-live-demo-checklist)

---

## 1. Requirements

| Need | Notes |
|---|---|
| Windows 10 or 11 | WPF, the global hotkey and System.Speech are Windows-only |
| [.NET 11 SDK](https://dotnet.microsoft.com/download) | Check with `dotnet --list-sdks` (it should list `11.x`) |
| Microphone | Any input device set as the Windows default |
| Speakers / headphones | For the dialogue blips |
| `Assets/Sounds/blip.wav` | Optional. The blip played per letter (not in the repo). Without it she talks silently. |
| Gemini API key | Optional. Without one, the app runs in [Demo mode](#8-demo-mode). |
| A skin folder | `sheet.png`, `sheet.xml`, `pet.json` and the bubble art. See [Creating your own pet](CREATING-YOUR-OWN-PET.md). |

---

## 2. Install and build

```powershell
git clone <your-fork-url> DesktopPet
cd DesktopPet
dotnet build
```

The build should finish with `0 Error(s)`. NuGet restores the two packages, `NAudio` and `System.Speech`, automatically.

### Put the skin in place

Character sprites are **not in the repository** (see the README's [Sprite assets](../README.md#-sprite-assets) note). Copy your skin files into:

```
Assets/skins/teio/
├── sheet.png
├── sheet.xml
├── pet.json
├── bubble.png        (already in the repo)
└── bubble_tail.png   (already in the repo)
```

`skins/teio/` at the repo root also works. The app searches next to the exe and then every parent folder, so you never have to copy assets into `bin/`.

---

## 3. Get a Gemini API key

1. Open Google AI Studio and create an API key (the free tier is enough).
2. Store it as a user environment variable:

   ```powershell
   setx GEMINI_API_KEY "your-key-here"
   ```

3. **Open a new terminal.** `setx` doesn't change terminals that are already open. (The app also reads the user environment directly, so restarting the app is enough, but a new terminal keeps `dotnet run` and the app consistent.)

To check that it's set, without printing the key:

```powershell
[bool][Environment]::GetEnvironmentVariable('GEMINI_API_KEY','User')
```

The key is never written to the log, shown in the bubble, or stored anywhere by the app.

---

## 4. Run the pet

```powershell
dotnet run --project src/DesktopPet
```

What you should see:

- Your pet appears at the **bottom-right** of the main screen, standing on top of the taskbar.
- She plays her idle animation and always floats above other windows.
- There is no taskbar button and no window frame. Right-click her for the menu.

To quit, right-click → **Exit**.

---

## 5. Talking to your pet

| Step | You do | The pet does |
|---|---|---|
| 1 | Press **Ctrl+Alt+Space** (or click her, or **Talk** in the menu) | Plays the *listening* animation and records the microphone |
| 2 | Speak your question | Keeps listening |
| 3 | Press **Ctrl+Alt+Space** again | Switches to *thinking* and shows `...` in the bubble |
| 4 | Wait (Gemini 1–5 s, Claude Code ~6 s, OpenCode longer) | Types the answer into the bubble with a blip per letter |
| 5 | Done | Goes back to idle. The bubble fades out 3 s after the text is typed. |

Tips:

- Speak for **at least half a second**. Shorter recordings are dropped with "Huh? I didn't catch that!" and no API call is made.
- She answers **in the language you spoke**.
- She remembers the last few exchanges, so follow-up questions work ("and what about tomorrow?").
- Pressing the hotkey while she is talking cuts her off and starts listening again.
- Pressing it while she is thinking does nothing. Wait for the answer.
- **Click the bubble** to dismiss it early.

### If the hotkey is taken

Some apps (launchers, IMEs, chat tools) already use Ctrl+Alt+Space. If so, the pet says:

> Ctrl+Alt+Space is taken by another app, so use Ctrl+Alt+Shift+Space to talk to me!

Use **Ctrl+Alt+Shift+Space** instead. The **Talk** menu item shows which hotkey is active. Clicking her always works.

---

## 6. Moving and walking

- **Drag:** hold the left mouse button on her and move. When you let go, she drops back onto the taskbar at that horizontal position.
- **Click** (press and release without moving) toggles talking, the same as the hotkey.
- **Walking:** while idle, every 8–20 seconds she walks 100–400 px left or right along the taskbar, then stops facing that way. She never walks off screen, and never walks while listening, thinking or talking.
- Untick **Allow walking** in the menu to keep her in one place.

---

## 7. The right-click menu

| Item | What it does |
|---|---|
| **Talk** | Starts or stops recording, like the hotkey. Shows the active shortcut. |
| **Say hi** | Shows a test line in the bubble (handy for checking the font and layout) |
| **Allow walking** | Enables or disables wandering (on by default) |
| **Demo mode** | Switches between the offline demo brain and the main brain (`PET_BRAIN`) |
| **Volume** | Mute, 25, 50, 75 or 100 % for the dialogue blips. Remembered between runs. |
| **Reload skin** | Re-reads `pet.json`, `sheet.xml`/`sheet.png` and the bubble art without restarting |
| **Exit** | Closes the app |

**Reload skin** is the fastest way to tune `pet.json` (fps, frames, bubble padding, typing speed): edit, save, reload.

---

## 8. Demo mode

Demo mode is an offline backup for live presentations. It skips the API and cycles through 5 canned replies after a 1-second thinking pause. Everything else still runs for real: microphone, animations, bubble, typewriter and voice.

| How it turns on | |
|---|---|
| Automatically | When `GEMINI_API_KEY` is not set |
| From the menu | Right-click → **Demo mode** (toggle at any time, no restart) |
| At startup | `PET_BRAIN=demo` (see below) |

If you turn Demo mode **off** without a key, the pet warns you that she can only answer in Demo mode.

---

## 9. Choosing the brain, model and skin

All settings are optional environment variables:

| Variable | Default | Example |
|---|---|---|
| `GEMINI_API_KEY` | (none) | `setx GEMINI_API_KEY "..."` |
| `GEMINI_MODEL` | `gemini-2.5-flash` | `setx GEMINI_MODEL "gemini-2.5-flash-lite"` |
| `PET_BRAIN` | `gemini` | `gemini`, `claude`, `opencode` or `demo` |
| `PET_SKIN` | `teio` | Folder name under `skins/` or `Assets/skins/` |

For one session only (PowerShell):

```powershell
$env:PET_BRAIN = "demo"
dotnet run --project src/DesktopPet
```

### Using your local agent (Claude Code or OpenCode)

```powershell
setx PET_BRAIN claude      # or: setx PET_BRAIN opencode
```

Restart the app. Your speech is turned into text **offline** by [Whisper](https://github.com/openai/whisper) (`pip install openai-whisper`; the `base.en` model, ~140 MB, downloads on first use). The model loads once at startup (~10 s), then each question takes 1–2 s to transcribe. Set `WHISPER_MODEL=small.en` for better accuracy (slower), or `PET_STT=windows` to use the built-in Windows recognizer instead. Without Python/Whisper the pet falls back to the Windows recognizer automatically (English only, much less accurate). The text is then sent to `claude -p` / `opencode run` in `%LOCALAPPDATA%\DesktopPet\agent`. Follow-ups continue the same session. The CLI must be on `PATH` and already logged in. It runs with its normal permissions: nothing is auto-approved.

The pet's personality is the `persona` text in `pet.json`. Edit it to change how she talks, then restart the app (the persona is read when the Gemini brain is created).

---

## 10. Changing the bubble font

The bubble uses the **first `.ttf` file in `Assets/Fonts/`**. The repo ships with Pixelify Sans. To change it:

1. Download a pixel font, e.g. [Press Start 2P](https://fonts.google.com/specimen/Press+Start+2P) or [Pixelify Sans](https://fonts.google.com/specimen/Pixelify+Sans).
2. Put the `.ttf` in `Assets/Fonts/` and remove the others (only the first one found is used).
3. Restart the app.

With no `.ttf` there, the bubble falls back to Consolas.

---

## 11. Changing the voice

Undertale-style: each letter typed in the bubble plays one short blip from `Assets/Sounds/blip.wav`. Spaces and punctuation are silent, and the text pauses briefly after `.`, `!`, `?` and `,`.

- Swap in any short (~50 ms) WAV to change her voice, then restart the app.
- Right-click → **Volume** to set Mute / 25 / 50 / 75 / 100 %.
- No file or no output device: the bubble still types, silently.

---

## 12. Building a standalone exe

```powershell
dotnet publish src/DesktopPet -c Release -r win-x64 --self-contained false -o publish
```

Then copy your skin and font next to the exe:

```
publish/
├── DesktopPet.exe
├── skins/teio/...        (sheet.png, sheet.xml, pet.json, bubble.png, bubble_tail.png)
└── Assets/Fonts/...      (optional .ttf)
```

Run `publish\DesktopPet.exe`. The target machine needs the .NET 11 Desktop Runtime, or publish with `--self-contained true`.

---

## 13. Troubleshooting

| Symptom | Fix |
|---|---|
| **"Could not load the pet skin"** at startup | The skin folder is missing or incomplete. Check that `Assets/skins/teio/pet.json` (or `skins/teio/pet.json`) exists, along with `sheet.xml` and `sheet.png`. |
| **"I can't hear anything... is a microphone connected and allowed?"** | Open **Settings → Privacy & security → Microphone** and turn on *Microphone access* and *Let desktop apps access your microphone*. Then check **Settings → System → Sound → Input** for the right default device. |
| She answers, but clearly didn't hear you | The recording is probably silent: wrong default mic, mic muted, or privacy settings. See the row above. |
| **"Hmm, my API key didn't work"** | The key is invalid or revoked. Create a new one, run `setx GEMINI_API_KEY "..."` again, and restart the app. |
| **"I need a Gemini API key first!"** | No key found. Set it (§3) or use Demo mode. |
| **"Teio's tired... try again in a minute!"** | Free-tier rate limit (HTTP 429). Wait a minute, or switch to Demo mode. |
| **"That took too long..."** | Gemini didn't answer within 30 s. Try again, or use a lighter model via `GEMINI_MODEL`. |
| **"I can't reach the internet right now!"** | No network, or a proxy/firewall is blocking `generativelanguage.googleapis.com`. |
| The hotkey does nothing | Another app owns it. Watch for the startup message and use Ctrl+Alt+Shift+Space, or click her. |
| No blips, but the bubble types | `Assets/Sounds/blip.wav` is missing, **Volume** is on Mute, or the default playback device is wrong. See §11. |
| **"I can't find Claude Code on this PC"** | `claude` / `opencode` isn't on `PATH`. Install it and log in once in a terminal. |
| **"... didn't answer me"** | The agent CLI failed (often not logged in). The log has its error output. |
| **"I couldn't make out any words"** | Offline speech recognition heard nothing. Speak clearly in English, closer to the mic. |
| Sprite looks blurry | It shouldn't. Make sure `pixelArt` is `true` in `pet.json` and `scale` is a whole number. |
| She's in the wrong place after changing displays or the taskbar | Drag her once. She re-snaps to the current taskbar. |

### Log file

Everything noteworthy (Gemini status codes and error messages, agent CLI errors, sound problems, unexpected exceptions) goes to:

```
%LOCALAPPDATA%\DesktopPet\log.txt
```

It never contains your API key or your audio.

---

## 14. Privacy

- Audio is recorded **only** between your two hotkey presses, kept in memory, and sent to Gemini only if it is at least 0.5 s long. Nothing is written to disk.
- In Demo mode nothing leaves your machine.
- With `PET_BRAIN=claude` / `opencode`, audio never leaves the machine: it is transcribed locally and only the text goes to your agent (and from there to whatever model it uses).
- Conversation history (the last 6 text turns) lives in memory only and is gone when the app exits.
- Requests go only to `generativelanguage.googleapis.com`, authenticated with your key in the `x-goog-api-key` header.

---

## 15. Live demo checklist

1. `dotnet build` → `0 Error(s)`.
2. Start the app and confirm she is on the taskbar and idling.
3. Right-click → **Say hi** to check the bubble and font.
4. Do one real question with the hotkey to confirm the mic, the key and the voice.
5. If the network or the key is in doubt, switch on **Demo mode** before going on stage.
6. Untick **Allow walking** if you need her to stay in one spot for the camera.
