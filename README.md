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

A pixel-art AI desktop pet for Windows. She stands on your taskbar above every window, idles and wanders around, and answers your voice questions in an Undertale-style pixel speech bubble, blipping along as each letter types out. The default skin is Tokai Teio, and her brain is the Google Gemini API (free tier), or your local Claude Code / OpenCode.

---

## Overview

Press a hotkey and talk. The pet plays a **listening** animation while you speak, **thinks** while the AI works, then **talks**: the reply types into a pixel bubble with a dialogue blip per letter, Undertale style.

- **Pixel-perfect rendering:** Sparrow (FNF-style) atlas, integer scaling, nearest-neighbour everywhere, positions snapped to whole pixels.
- **Directional skins:** pre-drawn left- and right-facing frames. The sprite is never mirrored.
- **Lives on the taskbar:** idles, walks along it, can be dragged, and always lands back on it.
- **Voice in, blips out:** NAudio recording, Gemini audio understanding (or offline Whisper speech-to-text for local agents), Undertale-style dialogue blips with a volume control.
- **Pluggable brains:** `IPetBrain` interface, with Gemini, Claude Code, OpenCode and an offline Demo brain built in.
- **Demo-safe:** a missing key, no microphone, rate limits and network errors become friendly bubble lines, never crashes.

---

## Quick Start

**Requirements:** Windows 10/11, [.NET 11 SDK](https://dotnet.microsoft.com/download), a microphone, and the skin files (see [Sprite assets](#-sprite-assets)).

```powershell
# 1. Set your Gemini API key once, then open a NEW terminal
setx GEMINI_API_KEY "your-key-here"

# 2. Build and run
dotnet build
dotnet run --project src/DesktopPet
```

No API key? Use your local agent instead: `setx PET_BRAIN claude` (or `opencode`). With neither, the app starts in **Demo mode** automatically.

**Dialogue sound:** put a short blip at `Assets/Sounds/blip.wav` (not in the repo). Without it she talks silently.

---

## Controls

| Action | How |
|---|---|
| Talk | **Ctrl+Alt+Space** to start, speak, **Ctrl+Alt+Space** to stop (or click the pet) |
| Move | Left-drag. She drops back onto the taskbar. |
| Dismiss bubble | Click it |
| Menu | Right-click: Talk · Say hi · Allow walking · Demo mode · Volume · Reload skin · Exit |

> If another app already owns Ctrl+Alt+Space, the pet tells you and switches to **Ctrl+Alt+Shift+Space**.

---

## Demo Mode

An offline backup for live demos: it skips the API and cycles 5 canned replies after a 1 s thinking pause, while the microphone, animations, bubble and voice all still run for real.

It turns on automatically when `GEMINI_API_KEY` is missing. Toggle it from the right-click menu, or start with `PET_BRAIN=demo`.

---

## Configuration

| Variable | Default | Purpose |
|---|---|---|
| `GEMINI_API_KEY` | (none) | Gemini API key. Never logged or shown. |
| `GEMINI_MODEL` | `gemini-2.5-flash` | Gemini model |
| `PET_BRAIN` | `gemini` | `gemini`, `claude` (Claude Code), `opencode` or `demo` |
| `PET_SKIN` | `teio` | Skin folder under `skins/` or `Assets/skins/` |

Animation speeds, scale, the persona and the bubble style live in the skin's `pet.json`.

**Font:** the bubble uses the first `.ttf` in `Assets/Fonts/` (Pixelify Sans is included), otherwise Consolas.

---

## Troubleshooting

| Problem | Fix |
|---|---|
| "I can't hear anything..." | **Settings → Privacy & security → Microphone**: allow microphone access *and* desktop apps |
| "My API key didn't work" | Re-run `setx GEMINI_API_KEY "..."` with a valid key and restart the app |
| "Teio's tired... try again in a minute!" | Free-tier rate limit. Wait, or turn on Demo mode. |
| Hotkey does nothing | Another app owns it. Use Ctrl+Alt+Shift+Space or click the pet. |

Log file: `%LOCALAPPDATA%\DesktopPet\log.txt`. More in the [full guide](docs/HOW-TO-USE.md#13-troubleshooting).

---

## 🎨 Sprite assets

**The character sprite files are not included in this repository.** The Tokai Teio sprites are game art and can't be redistributed, so `.gitignore` excludes everything under `skins/` except the skins README and the original speech-bubble art (`bubble.png`, `bubble_tail.png`).

To run the app, place your skin files (`sheet.png`, `sheet.xml`, `pet.json`) in `Assets/skins/teio/`, or make your own pet with the [creation guide](docs/CREATING-YOUR-OWN-PET.md).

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
├── Audio/              AudioRecorder · Voice (dialogue blips) · SpeechToText
├── AI/                 IPetBrain · GeminiBrain · CliAgentBrain · DemoBrain
└── Input/              HotkeyManager (RegisterHotKey)
Assets/
├── Fonts/              pixel font for the bubble
└── skins/              pet skins (sprites not committed)
docs/                   full guides
```

**Tech stack:** .NET 11 · WPF · C# 15 · NAudio · System.Speech · HttpClient + System.Text.Json
