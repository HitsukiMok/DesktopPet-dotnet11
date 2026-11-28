<div align="center">

<h1>Desktop Pet with dotnet 11</h1>

<p><em>Pixel-perfect&nbsp;·&nbsp;voice-driven&nbsp;·&nbsp;always on top&nbsp;·&nbsp;offline demo mode</em></p>

![.NET](https://img.shields.io/badge/.NET-11-512BD4?style=for-the-badge&logo=dotnet&logoColor=white)
![C#](https://img.shields.io/badge/C%23-15-239120?style=for-the-badge&logo=csharp&logoColor=white)
![WPF](https://img.shields.io/badge/UI-WPF-0078D4?style=for-the-badge&logo=windows&logoColor=white)
![Gemini](https://img.shields.io/badge/brain-Gemini-8E75B2?style=for-the-badge&logo=googlegemini&logoColor=white)
![Offline demo](https://img.shields.io/badge/demo%20mode-offline-0f766e?style=for-the-badge)
![Platform](https://img.shields.io/badge/platform-Windows-2ea44f?style=for-the-badge&logo=windows&logoColor=white)

</div>

A pixel-art AI desktop pet for Windows. She stands on your taskbar above every window, idles and wanders around, and answers your voice questions in a Clippy-style pixel speech bubble, with an Undertale-style blip per letter. The default skin is Tokai Teio. Her brain is your local Claude Code / OpenCode, or the Google Gemini API.

<div align="center"> <p>This repository is created for .NET Conference 2026 Manila ^^</p> </div>

---

## Overview

Press a hotkey and talk. The pet plays a **listening** animation while you speak, **thinks** while the AI works, then **talks**: the reply is typed into a pixel bubble with an Undertale-style blip for every letter.

- **Pixel-perfect rendering:** Sparrow (FNF-style) atlas, integer scaling, nearest-neighbour everywhere, positions snapped to whole pixels.
- **Directional skins:** pre-drawn left- and right-facing frames. The sprite is never mirrored.
- **Lives on the taskbar:** idles, walks along it, can be dragged, and always lands back on it.
- **Your own AI as the brain:** Claude Code or OpenCode on your PC, or Gemini in the cloud, all behind one `IPetBrain` interface.
- **Offline ears:** local Whisper speech-to-text, with Windows speech recognition as a fallback.
- **Demo-safe:** a missing key or agent, no microphone, rate limits and timeouts become friendly bubble lines, never crashes.

---

## Quick Start

**Requirements:** Windows 10/11, [.NET 11 SDK](https://dotnet.microsoft.com/download), and a microphone. The Tokai Teio skin is included.

### 1. Pick a brain (once)

**Option A: a local agent (recommended, no API key)**

```powershell
# Claude Code (or OpenCode: use "opencode" below), installed and logged in
claude -p "say hi"            # check it answers

# Whisper for good speech-to-text (optional; falls back to Windows recognition)
pip install openai-whisper

setx PET_BRAIN claude
```

**Option B: Gemini**

```powershell
setx GEMINI_API_KEY "your-key-here"
setx PET_BRAIN gemini
```

`setx` only affects **new** terminals, so open a new one afterwards.

### 2. Run her

```powershell
dotnet run --project src/DesktopPet
```

Or build once and start the exe directly: `src\DesktopPet\bin\Debug\net11.0-windows\DesktopPet.exe`.

The first line in `%LOCALAPPDATA%\DesktopPet\log.txt` says which brain is active (`Brain: Claude Code`). With Whisper, the first start downloads the model (~140 MB), then `Whisper ready` appears after about 10 s.

No key and no agent? It still runs: the app starts in **Demo mode**.

---

## Controls

| Action | How |
|---|---|
| Talk | **Ctrl+Alt+Space** to start, speak, **Ctrl+Alt+Space** to stop (or click the pet) |
| Move | Left-drag. She drops back onto the taskbar. |
| Dismiss bubble | Click it |
| Menu | Right-click: Talk · Allow walking · Demo mode · Volume · Say hi · Reload skin · Exit |

> If another app already owns Ctrl+Alt+Space, the pet tells you and switches to **Ctrl+Alt+Shift+Space**.

---

## Demo Mode

An offline backup for live demos: it skips the AI and cycles 5 canned replies after a 1 s thinking pause, while the microphone, animations, bubble and voice all still run for real.

It turns on automatically when Gemini is selected without a `GEMINI_API_KEY`. Toggle it from the right-click menu, or start with `PET_BRAIN=demo`.

---

## Configuration

| Variable | Default | Purpose |
|---|---|---|
| `PET_BRAIN` | `gemini` | `claude`, `opencode`, `gemini` or `demo` |
| `GEMINI_API_KEY` | (none) | Gemini API key. Never logged or shown. |
| `GEMINI_MODEL` | `gemini-2.5-flash` | Gemini model |
| `WHISPER_MODEL` | `base.en` | Whisper model (`small.en` is more accurate but slower) |
| `PET_STT` | (Whisper) | `windows` forces Windows speech recognition |
| `PET_SKIN` | `teio` | Skin folder under `skins/` or `Assets/skins/` |

Animation speeds, scale, the persona and the bubble style (including `fontSize`) live in the skin's `pet.json`.

**Font:** the bubble uses the first `.ttf` in `Assets/Fonts/` (Determination is included), otherwise Consolas. Pixel fonts look sharp only at multiples of their grid (12, 24 or 36 for Determination).

**Voice:** each letter plays `Assets/Sounds/blip.wav` (included; swap in any short WAV). Volume is in the right-click menu.

---

## Troubleshooting

| Problem | Fix |
|---|---|
| "My API key didn't work" while you wanted Claude | `PET_BRAIN` isn't set: `setx PET_BRAIN claude`, then restart the pet |
| "I can't find Claude Code on this PC" | Install it and make sure `claude` runs in a terminal |
| "...didn't answer me... check the log!" | The agent isn't logged in or hit a limit. Run `claude -p "hi"` to see why. |
| She mishears you | Install Whisper (`pip install openai-whisper`), speak closer to the mic |
| "I can't hear anything..." | **Settings → Privacy & security → Microphone**: allow microphone access *and* desktop apps |
| No blips | Check **Volume** isn't Mute and `Assets/Sounds/blip.wav` exists |
| "Teio's tired... try again in a minute!" | Gemini free-tier rate limit. Wait, or turn on Demo mode. |
| Hotkey does nothing | Another app owns it. Use Ctrl+Alt+Shift+Space or click the pet. |

Log file: `%LOCALAPPDATA%\DesktopPet\log.txt`. More in the [full guide](docs/HOW-TO-USE.md#13-troubleshooting).

---

## 🎨 Sprite assets

The Tokai Teio skin in `Assets/skins/teio/` (`sheet.png`, `sheet.xml`, `pet.json`, bubble art) is included as a **reference skin** for this educational, non-commercial project, so the app runs straight after cloning.

Tokai Teio and her likeness belong to their respective rights holders (Uma Musume: Pretty Derby, Cygames). This project isn't affiliated with or endorsed by them. If you're a rights holder and want the sprites removed, open an issue and they will be taken down.

Want your own pet? Follow the [creation guide](docs/CREATING-YOUR-OWN-PET.md).

---

## Documentation

| Document | What's inside |
|---|---|
| [How to Use](docs/HOW-TO-USE.md) | Full user guide: setup, every control, settings, voices, publishing, troubleshooting, privacy |
| [Creating Your Own Agent Desktop Pet](docs/CREATING-YOUR-OWN-PET.md) | Drawing and packing a skin, `pet.json`, bubble art, persona, writing your own AI brain |
| [Architecture](docs/ARCHITECTURE.md) | Components, state machine, voice pipeline, rendering and bubble math, threading, error handling |

---

## Project Structure

```
src/DesktopPet/
├── MainWindow          pet window: drag, menu, walking, brain selection
├── BubbleWindow        nine-slice pixel speech bubble + typewriter
├── PetController.cs    state machine: Idle · Walking · Listening · Thinking · Talking
├── Sprites/            SparrowAtlas · Skin (pet.json) · SpriteAnimator
├── Audio/              AudioRecorder · SpeechToText + whisper_stt.py · Voice (blips)
├── AI/                 IPetBrain · GeminiBrain · CliAgentBrain · DemoBrain
└── Input/              HotkeyManager (RegisterHotKey)
Assets/
├── Fonts/              pixel font for the bubble
└── skins/              pet skins (sprites not committed)
docs/                   full guides
```

**Tech stack:** .NET 11 · WPF · C# 15 · NAudio · System.Speech · HttpClient + System.Text.Json
