# Architecture

This document describes how **Desktop Pet with dotnet 11** is built: the components, how they talk to each other, which thread each one runs on, and the exact rules behind rendering, walking, the speech bubble and the AI call.

- [1. High-level view](#1-high-level-view)
- [2. Source layout](#2-source-layout)
- [3. Startup sequence](#3-startup-sequence)
- [4. State machine](#4-state-machine)
- [5. Voice pipeline](#5-voice-pipeline)
- [6. Brains (`IPetBrain`)](#6-brains-ipetbrain)
- [7. Sprite rendering](#7-sprite-rendering)
- [8. Walking and positioning](#8-walking-and-positioning)
- [9. Speech bubble](#9-speech-bubble)
- [10. Global hotkey](#10-global-hotkey)
- [11. Threading model](#11-threading-model)
- [12. Error handling](#12-error-handling)
- [13. Configuration reference](#13-configuration-reference)

---

## 1. High-level view

```mermaid
flowchart LR
    subgraph Input
        HK[HotkeyManager<br/>RegisterHotKey]
        CL[Click / Talk menu]
    end

    subgraph UI["UI thread (WPF Dispatcher)"]
        MW[MainWindow<br/>pet window, drag, menu, walking]
        PC[PetController<br/>state machine]
        SA[SpriteAnimator]
        BW[BubbleWindow<br/>nine-slice + typewriter]
    end

    subgraph Background
        AR[AudioRecorder<br/>NAudio WaveIn]
        VO[Voice<br/>NAudio WaveOut blips]
        BR[IPetBrain<br/>Gemini / CliAgent / Demo]
    end

    subgraph Skin["skins/teio"]
        PJ[pet.json]
        SX[sheet.xml + sheet.png]
        BP[bubble.png + bubble_tail.png]
    end

    HK --> PC
    CL --> PC
    MW --> PC
    PC -- StateChanged --> MW
    MW --> SA
    PC --> AR
    PC --> BR
    PC --> BW
    BW -- CharTyped / TypingFinished --> PC
    PC --> VO
    PJ --> MW
    SX --> SA
    BP --> BW
    BR -- HTTPS --> GEM[(Gemini API)]
```

Responsibilities are split like this:

| Component | Owns | Does not know about |
|---|---|---|
| `MainWindow` | Pet window, menu, drag, walking, hotkey registration, choosing the brain | Audio, HTTP |
| `PetController` | Voice state machine, recorder, dialogue voice, the active brain | Gemini (only sees `IPetBrain`), sprites |
| `SpriteAnimator` | Which frame is on screen, per-animation fps | States other than as an animation key |
| `BubbleWindow` | Bubble art, text layout, typewriter, fade | Why it is showing text |
| `IPetBrain` implementations | Turning input into a `PetReply`, their own history | UI |

---

## 2. Source layout

```
src/DesktopPet/
├── App.xaml(.cs)            Global exception handlers (log, never crash)
├── MainWindow.xaml(.cs)     Pet window: skin loading, drag, menu, walking, brain selection
├── BubbleWindow.xaml(.cs)   Speech bubble window + PixelFont loader
├── PetController.cs         PetState enum + voice-flow state machine
├── Log.cs                   %LOCALAPPDATA%\DesktopPet\log.txt
├── Sprites/
│   ├── Skin.cs              pet.json model, loader, skin folder resolution
│   ├── SparrowAtlas.cs      Sparrow XML parser, untrimmed 64x64 frame cache
│   └── SpriteAnimator.cs    Play(state), Facing, DispatcherTimer, AnimationCompleted
├── Audio/
│   ├── AudioRecorder.cs     16 kHz / 16-bit / mono WAV into a MemoryStream
│   ├── SpeechToText.cs      Offline System.Speech dictation (for text-only brains)
│   └── Voice.cs             Undertale-style blip per typed letter, volume
├── AI/
│   ├── IPetBrain.cs         IPetBrain + PetReply
│   ├── GeminiBrain.cs       Gemini generateContent client
│   ├── CliAgentBrain.cs     Claude Code / OpenCode CLI, one turn per question
│   └── DemoBrain.cs         Offline canned replies
└── Input/
    └── HotkeyManager.cs     RegisterHotKey P/Invoke + WM_HOTKEY hook
```

Packages: `NAudio` (recording and blip playback) and `System.Speech` (offline speech-to-text for CLI brains). Everything else is the .NET 11 base library (`HttpClient`, `System.Text.Json`, WPF).

---

## 3. Startup sequence

```mermaid
sequenceDiagram
    participant App
    participant MW as MainWindow
    participant Skin
    participant Atlas as SparrowAtlas
    participant PC as PetController
    participant HK as HotkeyManager

    App->>MW: construct (StartupUri)
    MW->>MW: SourceInitialized → read DPI scale
    MW->>Skin: ResolveFolder() + Load(pet.json)
    MW->>Atlas: Load(sheet.xml) → build all frames
    MW->>MW: size window = 64 × scale / dpi
    MW->>PC: new PetController(CreateStartupBrain(), bubble)
    MW->>MW: place bottom-right on the work area
    MW->>MW: BuildMenu()
    MW->>HK: Register Ctrl+Alt+Space (fallback Ctrl+Alt+Shift+Space)
    MW->>MW: start walk scheduler (8–20 s)
```

If the skin cannot be loaded, a message box explains why and the app closes. This is the only case where the app exits by itself.

### Skin folder resolution (`Skin.ResolveFolder`)

1. The folder name is `PET_SKIN`, or `teio` if that is not set.
2. Starting at the exe directory and walking up through every parent, the first folder containing a `pet.json` wins:
   - `<dir>/skins/<name>`
   - `<dir>/Assets/skins/<name>`

Because of this, `dotnet run` finds the repo's `Assets/skins/teio` from `bin/Debug/net11.0-windows/` without copying any assets.

### Brain selection (`MainWindow.CreateStartupBrain`)

| `PET_BRAIN` | `GEMINI_API_KEY` | Brain at startup |
|---|---|---|
| `demo` | any | `DemoBrain` |
| `claude` / `opencode` | any | `CliAgentBrain` |
| `gemini` / unset | set | `GeminiBrain` |
| `gemini` / unset | missing | `DemoBrain` (logged) |

The **Demo mode** menu toggle sets `PetController.Brain` at runtime. `GeminiBrain` is created lazily and reused, so its history survives toggling.

---

## 4. State machine

`PetState` = `Idle`, `Walking`, `Listening`, `Thinking`, `Talking`. `PetController` holds the current state and raises `StateChanged`. `MainWindow` reacts by stopping the walk timer (for any non-walking state) and calling `SpriteAnimator.Play(state)`.

```mermaid
stateDiagram-v2
    [*] --> Idle
    Idle --> Walking: walk timer (8–20 s) and "Allow walking"
    Walking --> Idle: target reached / drag / walking disabled
    Idle --> Listening: toggle
    Walking --> Listening: toggle
    Listening --> Idle: recording < 0.5 s ("Huh? I didn't catch that!")
    Listening --> Idle: no microphone
    Listening --> Thinking: toggle (recording ≥ 0.5 s)
    Thinking --> Talking: brain reply (or friendly error)
    Talking --> Idle: TypingFinished
    Talking --> Listening: toggle (cuts the line off)
```

"Toggle" means the hotkey, a click on Teio, or the **Talk** menu item. A toggle while `Thinking` is ignored.

### Animation mapping

| State | pet.json key | Default prefix in the Teio skin |
|---|---|---|
| Idle | `idle` | `stand` |
| Walking | `walk` | `walk` |
| Listening | `listening` | `listen` (frames `0,0,0,1,2,1,0,3`) |
| Thinking | `thinking` | `listen` (frames `0,3,0,3`) |
| Talking | `talking` | `talk` (frames `0,1,2,1`) |

A state with no animation in `pet.json`, or whose prefix has no frames in the atlas, falls back to `idle`.

---

## 5. Voice pipeline

```mermaid
sequenceDiagram
    actor User
    participant PC as PetController
    participant AR as AudioRecorder
    participant BW as BubbleWindow
    participant BR as IPetBrain
    participant VO as Voice

    User->>PC: toggle
    PC->>BW: Dismiss()
    PC->>AR: Start()
    PC->>PC: State = Listening
    User->>PC: toggle
    PC->>AR: StopAsync() → (wav, duration)
    alt duration < 0.5 s
        PC->>BW: "Huh? I didn't catch that!"
        PC->>PC: State = Idle
    else
        PC->>PC: State = Thinking
        PC->>BW: ShowThinking() (animated dots)
        PC->>BR: AskAsync(wav, null, ct)
        BR-->>PC: PetReply(heard, text, isError)
        PC->>PC: State = Talking
        PC->>BW: ShowMessage(text)
        loop each typed character
            BW-->>PC: CharTyped(c)
            PC->>VO: OnChar(c) (blip on letters/digits)
        end
        BW-->>PC: TypingFinished
        PC->>PC: State = Idle
        PC->>BW: HideLater() (3 s, then 300 ms fade)
    end
```

### Recording (`AudioRecorder`)

- Format: PCM, 16 000 Hz, 16-bit, mono (32 000 bytes/s). NAudio `WaveIn` with 50 ms buffers.
- Samples are written by a `WaveFileWriter` into a `MemoryStream`. `StopAsync` waits for `RecordingStopped` (1 s at most), disposes the writer so the RIFF header is finalized, and returns the bytes.
- Duration = recorded bytes / 32 000. Anything under 0.5 s is never sent to the brain.
- `Start()` throws `InvalidOperationException` when there is no input device or it can't be opened. The controller turns that into a "microphone" bubble message.

### Dialogue voice (`Voice`)

The pet uses no TTS. It works the way Undertale dialogue does: every letter or digit the typewriter reveals plays one short blip (`Assets/Sounds/blip.wav`), and spaces and punctuation stay silent.

- **Playback.** The blip is decoded once into a `float[]`. One `WaveOut` (30 ms × 2 buffers) plays a `MixingSampleProvider` with `ReadFully = true`, wrapped in a `VolumeSampleProvider`, so a blip is just `AddMixerInput` with no device churn.
- **Blip spacing.** Blips are at least 55 ms apart, so fast text doesn't turn into a buzz.
- **Rhythm.** The typewriter holds for 8 ticks after `. ! ?` and for 4 after `, ; :` when a space follows.
- **End of talking.** Talking ends on `BubbleWindow.TypingFinished`. It fires when the text is fully typed, or when the bubble is clicked away mid-line.
- **Volume.** The right-click menu offers Mute and 25–100 %. The setting is saved in `%LOCALAPPDATA%\DesktopPet\volume.txt`.
- **No sound available.** With no blip file or no output device, this is logged and she talks silently.

### Local agent brain (`CliAgentBrain`)

- **Speech-to-text.** Claude Code and OpenCode take text only, so the WAV first goes through `SpeechToText`. That talks to a persistent Python worker (`whisper_stt.py`, OpenAI Whisper, `WHISPER_MODEL`, default `base.en`). The worker loads the model once, then takes a 4-byte length followed by the WAV on stdin, and returns one transcript line on stdout. Nothing touches disk. If Python/Whisper is missing, or `PET_STT=windows` is set, it falls back to System.Speech `DictationGrammar` (en-US). Both paths are fully offline.
- **Launch.** It runs `claude -p <prompt>` or `opencode run <prompt>` through `ArgumentList`, with no shell, so spoken text is never re-parsed. npm only installs an `opencode.cmd` shim; the pet starts the real `.exe` that shim points to instead of going through `cmd.exe`.
- **Session.** The working folder is `%LOCALAPPDATA%\DesktopPet\agent`. After the first answer `--continue` is added, so follow-ups resume only the pet's own session.
- **Prompt and output.** The persona and a "1–3 short sentences, plain text" instruction are prepended to every prompt. ANSI codes and OpenCode's `> agent · model` header line are stripped from the output.
- **Failures.** There's a 120 s timeout, and the process tree is killed on timeout or cancel. An agent that isn't found, exits non-zero or prints nothing turns into an in-character error line, with the details in the log.
- **Permissions.** The agents keep their normal permission settings and nothing skips approvals. In `-p` mode, any tool that needs approval is simply denied.

---

## 6. Brains (`IPetBrain`)

```csharp
public interface IPetBrain
{
    string Name { get; }
    Task<PetReply> AskAsync(byte[]? wavAudio, string? text, CancellationToken ct);
}

public record PetReply(string Heard, string Text, bool IsError = false);
```

Contract:

- A brain **never throws for expected failures**. It returns a `PetReply` with `IsError = true` and a short, speakable `Text`. (`PetController` still catches unexpected exceptions as a safety net.)
- A brain **owns its own conversation history**.
- `wavAudio` is for brains that understand audio directly. Text-only brains (for example a future OpenAI-compatible local agent server) get `text` after speech-to-text has run elsewhere.

### `GeminiBrain`

| Item | Value |
|---|---|
| Endpoint | `POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` |
| Auth | `x-goog-api-key` header from `GEMINI_API_KEY` |
| Model | `GEMINI_MODEL`, default `gemini-2.5-flash` |
| Timeout | 30 s (`HttpClient.Timeout`) |
| History | Last 6 text turns (`user` = the transcript in `heard`, `model` = `text`) |

Environment variables are read from the process first, then from the **user** environment. A key set with `setx` therefore works after restarting the app, even from a terminal opened earlier.

Request body:

```json
{
  "systemInstruction": { "parts": [{ "text": "<pet.json persona> Reply in the same language the user spoke." }] },
  "contents": [
    { "role": "user",  "parts": [{ "text": "<earlier transcript>" }] },
    { "role": "model", "parts": [{ "text": "<earlier reply>" }] },
    { "role": "user",  "parts": [
        { "inline_data": { "mime_type": "audio/wav", "data": "<base64 WAV>" } },
        { "text": "Respond to this voice message." }
    ]}
  ],
  "generationConfig": {
    "responseMimeType": "application/json",
    "responseSchema": {
      "type": "OBJECT",
      "properties": { "heard": { "type": "STRING" }, "text": { "type": "STRING" } },
      "required": ["heard", "text"]
    }
  }
}
```

The reply is read from `candidates[0].content.parts[*].text`, joined, and parsed as `{ heard, text }`. If the model ignores the schema and returns plain text, that text is spoken as is. History is only updated on success.

Error mapping:

| Condition | What Teio says |
|---|---|
| No `GEMINI_API_KEY` | "I need a Gemini API key first! Set GEMINI_API_KEY, or turn on Demo mode." |
| HTTP 429 | "Teio's tired... try again in a minute!" |
| HTTP 401 / 403, or 400 mentioning "API key" | "Hmm, my API key didn't work. Can you check it?" |
| Other non-2xx | "Uh oh, my brain hiccupped. Try again?" |
| Empty or unparseable reply | "I lost my train of thought... say that again?" |
| 30 s timeout | "That took too long... let's try again!" |
| Network failure | "I can't reach the internet right now!" |
| Anything else | "Uh oh, something went wrong. Try again?" |

The key is never logged or displayed. For non-2xx responses, only the status code and Gemini's `error.message` go to the log.

### `DemoBrain`

Waits 1 s (honouring the cancellation token), then returns the next of 5 canned Teio-style lines in a loop. It keeps a 6-entry history only to honour the contract. It never touches the network.

---

## 7. Sprite rendering

### Sparrow atlas (`SparrowAtlas`)

`sheet.xml` entries look like:

```xml
<SubTexture name="walk_right0003" x="..." y="..." width="..." height="..."
            frameX="-17" frameY="-17" frameWidth="64" frameHeight="64"/>
```

At load time, every `SubTexture` is turned into its own frozen `BitmapSource`:

1. `sheet.png` is decoded once to raw BGRA32 bytes. The PNG's DPI is ignored, so nothing gets resampled.
2. A transparent `frameWidth × frameHeight` canvas is allocated. Missing `frameX/frameY` count as 0, and missing `frameWidth/frameHeight` equal `width/height`.
3. The trimmed rectangle is copied pixel by pixel to `(-frameX, -frameY)` on that canvas, clipped to both bounds.

Every frame of a skin therefore has the same size, and the feet stay at the same canvas position. That is what prevents jitter between frames of different trimmed sizes.

`GetFrames(prefix, facing)` returns `{prefix}_{left|right}0000, 0001, …` up to the first missing index, and caches the list. `ContentTop` records the highest drawn row across all frames and is used to aim the bubble tail at her head.

### Directional frames, no mirroring

Every animation has pre-drawn `_left` and `_right` sets. `SpriteAnimator.Facing` picks the set. **The sprite is never flipped with `ScaleX = -1`**, because mirrored art would put her hair streak and accessories on the wrong side.

### Animator (`SpriteAnimator`)

- `Play(state)` resolves the animation (falling back to idle), builds the play order (`frames` from pet.json, or `0..n-1`), and starts a `DispatcherTimer` at `1 / fps` (`fps` → `defaultFps` → 8).
- Calling `Play` with the current state does nothing, so the animation doesn't restart. Changing `Facing` swaps the frame set and keeps the current step.
- Looping animations wrap and raise `AnimationCompleted` once per cycle. Non-looping ones stop on the last frame and raise it once.

### Pixel-perfect scaling

- Window size = `frameWidth × scale` by `frameHeight × scale` device pixels (192 × 192 for Teio). WPF works in DIPs, so the size is divided by the monitor's DPI scale.
- `RenderOptions.BitmapScalingMode = NearestNeighbor` on the window and the `Image` when `pixelArt` is true. `UseLayoutRounding` and `SnapsToDevicePixels` are on.
- Every window position is rounded to a whole device pixel (`Snap`).
- `anchor: bottom-center`: the image is bottom-centered in a window of exactly the frame's scaled size, so the canvas's bottom-center is the window's bottom-center.

---

## 8. Walking and positioning

- **Placement:** at start, the window's right edge is at the work area's right edge, and its bottom is on `SystemParameters.WorkArea.Bottom`, the top of the taskbar.
- **Scheduler:** a `DispatcherTimer` fires every random 8–20 s. A walk only starts when "Allow walking" is checked and the state is `Idle`.
- **Target:** a random 100–400 px left or right, clamped to the work area. At an edge, the direction is forced away from it.
- **Movement:** a 16 ms `DispatcherTimer` moves her by `speedPxPerSec × dt` (dt is capped at 100 ms, so a stalled UI doesn't make her teleport). The position is kept as a double in device pixels and rounded on each tick.
- **End:** when she reaches the target the state goes back to `Idle`, keeping the facing direction of the walk.
- Any state other than `Walking` stops the movement timer immediately. Walks never happen while listening, thinking or talking.
- **Drag:** a left press stops any walk and calls `DragMove()`. On release, the window is clamped horizontally and dropped back onto the taskbar. If it moved 3 DIPs or less, the press counts as a click and toggles talking.

---

## 9. Speech bubble

`BubbleWindow` is a separate borderless, transparent, topmost window with `ShowActivated = false`, so it never steals focus and the pet window stays exactly sprite-sized.

### Layout

All math is in **bubble-art pixels** (`art = bubble.scale / dpi` DIPs each), so borders always land on whole pixels:

1. The text is measured with `MaxWidth = maxWidth − (padLeft + padRight) × art`.
2. Body width = `padL + padR + ceil(textWidth / art)`, and height likewise (never smaller than the two slices + 1).
3. `bubble.png` is nine-sliced **in software** at art resolution. Corners are copied, and edges and centre are stretched nearest-neighbour. The result is then drawn at `bubble.scale` with `NearestNeighbor`.
4. The tail (`bubble_tail.png`) is placed so it overlaps the body's bottom row by one art pixel.

### Placement

- Anchor = Teio's head: window horizontal centre, `Top + ContentTop × scale`. It is updated on every `LocationChanged`, so the bubble follows her while she walks or is dragged.
- The bubble is centred on the anchor, then clamped inside the work area.
- The tail is placed under the anchor, clamped between the left and right slices so it never sits on a rounded corner. Near the right screen edge, the bubble shifts left but the tail stays over her.

### Text and timing

| Behaviour | Rule |
|---|---|
| Font | First `.ttf` in `Assets/Fonts/` (16 px), otherwise Consolas (14 px). Aliased, display-mode text. |
| Typewriter | One character per `1 / typewriterCharsPerSec`. Characters not shown yet are laid out as transparent text, so words never jump between lines while typing. |
| Thinking | Animated `.` → `..` → `...` every 350 ms in a bubble sized for `...`. |
| Hide | `HideLater()` waits until typing has finished, then 3 s, then a 300 ms opacity fade. |
| Dismiss | Clicking the bubble fades it out immediately. |

---

## 10. Global hotkey

`HotkeyManager` calls `RegisterHotKey(hwnd, id, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_SPACE)` and hooks the pet window's `HwndSource` for `WM_HOTKEY`.

If another application already owns Ctrl+Alt+Space, registration fails (Win32 error 1409). The app then registers **Ctrl+Alt+Shift+Space**, updates the Talk menu's gesture text, and tells the user in the bubble. If both fail, the user is told to click Teio or use the menu. The hotkey is unregistered when the window closes.

---

## 11. Threading model

| Work | Thread |
|---|---|
| Windows, timers, state changes, bubble | UI dispatcher |
| Microphone callbacks (`DataAvailable`) | NAudio's capture thread (writes to the in-memory WAV only) |
| HTTP call to Gemini | async I/O, continuation back on the UI thread |
| Blip mixing and playback | NAudio `WaveOut` callback (only reads the mixer) |
| Speech-to-text, agent CLI process | thread pool / async process I/O; continuation back on the UI thread |
| Log file writes | caller's thread, serialized with a lock |

All state changes happen on the UI thread, so `PetController` needs no locks.

---

## 12. Error handling

The app is built so a demo never ends in a crash:

- `App` handles `DispatcherUnhandledException` (logged, marked handled) and `TaskScheduler.UnobservedTaskException` (logged, observed).
- `PetController.ToggleTalk` wraps the whole voice flow. Unexpected failures make Teio say "Oops, I tripped! Let's try that again."
- A missing microphone, a missing key, rate limits, timeouts and network errors all become bubble messages (see the table in [§6](#geminibrain)).
- If **Reload skin** fails, a message box shows the error and the pet keeps animating with the frames already loaded. If the bubble art fails to load, the previous bubble art is kept.
- Log: `%LOCALAPPDATA%\DesktopPet\log.txt`. It never contains the API key or audio.

---

## 13. Configuration reference

### Environment variables

| Variable | Default | Used by |
|---|---|---|
| `GEMINI_API_KEY` | (none) | `GeminiBrain`. If it's missing, the app starts in Demo mode. |
| `GEMINI_MODEL` | `gemini-2.5-flash` | `GeminiBrain` |
| `PET_BRAIN` | `gemini` | `MainWindow.CreateStartupBrain` (`gemini` or `demo`) |
| `PET_SKIN` | `teio` | `Skin.ResolveFolder` |

### pet.json

| Field | Type | Meaning |
|---|---|---|
| `name` | string | Display name (informational) |
| `atlas` | string | Atlas XML file, default `sheet.xml` |
| `scale` | int | Integer render scale for the sprite |
| `pixelArt` | bool | Nearest-neighbour scaling everywhere |
| `anchor` | string | `bottom-center` (the only supported value) |
| `defaultFps` | number | fps when an animation has none |
| `persona` | string | Gemini system instruction |
| `animations.<key>.prefix` | string | Frame name prefix in the atlas |
| `animations.<key>.fps` | number | Frames per second |
| `animations.<key>.loop` | bool | Loop or stop on the last frame |
| `animations.<key>.frames` | int[] | Optional play order of frame indices |
| `animations.walk.speedPxPerSec` | number | Walking speed in screen pixels/s |
| `bubble.image` / `bubble.tail` | string | Bubble body and tail images |
| `bubble.slice` | int[4] | Nine-slice borders `[l, t, r, b]` in art pixels |
| `bubble.scale` | int | Integer bubble scale |
| `bubble.textColor` | string | Text colour, e.g. `#000000` |
| `bubble.padding` | int[4] | Text padding `[l, t, r, b]` in art pixels |
| `bubble.maxWidth` | number | Max bubble width in screen pixels |
| `bubble.typewriterCharsPerSec` | number | Typewriter speed |

Animation keys: `idle`, `walk`, `listening`, `thinking`, `talking`. Unknown fields (such as `_note`) are ignored.
