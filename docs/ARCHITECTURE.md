# Architecture

This document describes how **Desktop Pet with dotnet 11** is built: the components, how they talk to each other, which thread each one runs on, and the exact rules behind rendering, walking, the speech bubble and the AI call.

The core is **pet-agnostic and brain-agnostic**. A *skin* (sprites, bubble art, persona) decides what the pet looks like and who it is. A *brain* (anything that implements `IPetBrain`) decides how it answers. Tokai Teio and Gemini / Claude Code / OpenCode are just the built-in examples.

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
        HK[Global hotkey]
        CL[Click / menu]
        MIC[(Microphone)]
    end

    subgraph Core["Core (UI thread)"]
        MW[MainWindow<br/>window · menu · drag · walking]
        PC[PetController<br/>state machine]
        SA[SpriteAnimator]
        BW[BubbleWindow<br/>nine-slice · typewriter]
    end

    subgraph Audio
        AR[AudioRecorder]
        VO[Voice<br/>dialogue blips]
    end

    subgraph Brain["Brain (pluggable)"]
        BR{{IPetBrain}}
    end

    subgraph Skin["Skin folder (PET_SKIN)"]
        PJ[pet.json<br/>animations · bubble · persona]
        SX[sheet.xml + sheet.png]
        BP[bubble art]
    end

    HK & CL --> PC
    MIC --> AR
    MW <-- StateChanged --> PC
    MW --> SA
    PC --> AR
    PC -- "AskAsync(wav)" --> BR
    BR -- PetReply --> PC
    PC --> BW
    BW -- CharTyped / TypingFinished --> PC
    PC --> VO
    PJ --> MW & BR
    SX --> SA
    BP --> BW
```

The two plug-in points are the **skin** and the **brain**. Everything inside *Core* and *Audio* is the same for every pet.

| Component | Owns | Does not know about |
|---|---|---|
| `MainWindow` | Pet window, menu, drag, walking, hotkey registration, choosing the brain | Audio, how a brain works |
| `PetController` | Voice state machine, recorder, dialogue voice, the active brain | Which brain it is (only sees `IPetBrain`), sprites |
| `SpriteAnimator` | Which frame is on screen, per-animation fps | States other than as an animation key |
| `BubbleWindow` | Bubble art, text layout, typewriter, fade | Why it is showing text |
| `Voice` | Blip playback and volume | What is being said |
| `IPetBrain` implementations | Turning a recording into a `PetReply`, their own history, their own speech-to-text if they need it | UI |

---

## 2. Source layout

```
src/DesktopPet/
├── App.xaml(.cs)            Global exception handlers (log, never crash)
├── MainWindow.xaml(.cs)     Pet window: skin loading, drag, menu, walking, volume, brain selection
├── BubbleWindow.xaml(.cs)   Speech bubble window + PixelFont loader
├── PetController.cs         PetState enum + voice-flow state machine
├── Log.cs                   %LOCALAPPDATA%\DesktopPet\log.txt
├── Sprites/
│   ├── Skin.cs              pet.json model, loader, skin folder resolution
│   ├── SparrowAtlas.cs      Sparrow XML parser, untrimmed frame cache
│   └── SpriteAnimator.cs    Play(state), Facing, DispatcherTimer, AnimationCompleted
├── Audio/
│   ├── AudioRecorder.cs     16 kHz / 16-bit / mono WAV into a MemoryStream
│   ├── SpeechToText.cs      Shared offline STT for text-only brains (Whisper, Windows fallback)
│   ├── whisper_stt.py       Persistent Whisper worker (copied next to the exe)
│   └── Voice.cs             Dialogue blip per typed letter, volume
├── AI/
│   ├── IPetBrain.cs         IPetBrain + PetReply
│   ├── GeminiBrain.cs       Audio-native: Gemini generateContent
│   ├── CliAgentBrain.cs     Text-only: Claude Code / OpenCode CLI
│   └── DemoBrain.cs         Offline canned replies
└── Input/
    └── HotkeyManager.cs     RegisterHotKey P/Invoke + WM_HOTKEY hook
```

Packages: `NAudio` (recording and blip playback) and `System.Speech` (fallback speech-to-text). Everything else is the .NET 11 base library (`HttpClient`, `System.Text.Json`, `Process`, WPF). Whisper is an optional external Python install, not a NuGet package.

---

## 3. Startup sequence

```mermaid
sequenceDiagram
    participant App
    participant MW as MainWindow
    participant Skin
    participant Atlas as SparrowAtlas
    participant Brain as IPetBrain
    participant PC as PetController
    participant HK as HotkeyManager

    App->>MW: construct (StartupUri)
    MW->>MW: SourceInitialized → read DPI scale
    MW->>Skin: ResolveFolder() + Load(pet.json)
    MW->>Atlas: Load(atlas xml) → build all frames
    MW->>MW: size window = frame size × scale / dpi
    MW->>Brain: CreateStartupBrain() (PET_BRAIN)
    Brain-->>Brain: optional warm-up (e.g. load Whisper)
    MW->>PC: new PetController(brain, bubble)
    MW->>MW: place bottom-right on the work area
    MW->>MW: BuildMenu() (restores saved volume)
    MW->>HK: Register Ctrl+Alt+Space (fallback Ctrl+Alt+Shift+Space)
    MW->>MW: start walk scheduler (8–20 s)
```

If the skin cannot be loaded, a message box explains why and the app closes. This is the only case where the app exits by itself.

### Skin folder resolution (`Skin.ResolveFolder`)

1. The folder name is `PET_SKIN`, or `teio` if that is not set.
2. Starting at the exe directory and walking up through every parent, the first folder containing a `pet.json` wins:
   - `<dir>/skins/<name>`
   - `<dir>/Assets/skins/<name>`

Because of this, `dotnet run` finds the repo's `Assets/skins/<name>` from `bin/Debug/net11.0-windows/` without copying any assets. The same parent walk finds `Assets/Fonts/` and `Assets/Sounds/`.

### Brain selection (`MainWindow.CreateStartupBrain`)

```mermaid
flowchart TD
    S([PET_BRAIN<br/>process env, then user env]) --> K{value}
    K -- "claude / opencode" --> P1[primary = CliAgentBrain]
    K -- "gemini / unset / demo" --> P2[primary = GeminiBrain]
    P1 --> D{"PET_BRAIN = demo?"}
    P2 --> D
    D -- yes --> DEMO[start with DemoBrain]
    D -- no --> R{"primary needs a key<br/>and it's missing?"}
    R -- yes --> DEMO
    R -- no --> PRI[start with primary]
```

The **Demo mode** menu toggle swaps `PetController.Brain` between `DemoBrain` and the *primary* brain at runtime. The primary brain is created once and reused, so its history survives toggling. Adding a new brain means adding one case here (see [Creating your own pet](CREATING-YOUR-OWN-PET.md)).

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
    Listening --> Idle: recording < 0.5 s
    Listening --> Idle: no microphone
    Listening --> Thinking: toggle (recording ≥ 0.5 s)
    Thinking --> Talking: brain reply (or friendly error)
    Talking --> Idle: TypingFinished
    Talking --> Listening: toggle (cuts the line off)
```

"Toggle" means the hotkey, a click on the pet, or the **Talk** menu item. A toggle while `Thinking` is ignored. The state machine has no idea which brain or skin is active.

### Animation mapping

Each state plays the `pet.json` animation with the same key:

| State | pet.json key | Example (Teio skin) |
|---|---|---|
| Idle | `idle` | `stand` |
| Walking | `walk` | `walk` |
| Listening | `listening` | `listen` (frames `0,0,0,1,2,1,0,3`) |
| Thinking | `thinking` | `listen` (frames `0,3,0,3`) |
| Talking | `talking` | `talk` (frames `0,1,2,1`) |

A state with no animation in `pet.json`, or whose prefix has no frames in the atlas, falls back to `idle`. The only required animation is `idle`.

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
        Note over BR: brain-specific (§6)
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

The controller always sends the raw recording. What happens inside `AskAsync` (cloud call, local speech-to-text, a subprocess, canned lines) is up to the brain.

### Recording (`AudioRecorder`)

- Format: PCM, 16 000 Hz, 16-bit, mono (32 000 bytes/s). NAudio `WaveIn` with 50 ms buffers.
- Samples are written by a `WaveFileWriter` into a `MemoryStream`. `StopAsync` waits for `RecordingStopped` (1 s at most), disposes the writer so the RIFF header is finalized, and returns the bytes.
- Duration = recorded bytes / 32 000. Anything under 0.5 s is never sent to the brain.
- `Start()` throws `InvalidOperationException` when there is no input device or it can't be opened. The controller turns that into a "microphone" bubble message.

### Dialogue voice (`Voice`)

There is no TTS. The voice works the way Undertale dialogue does: every letter or digit the typewriter reveals plays one short blip (`Assets/Sounds/blip.wav`), and spaces and punctuation stay silent. Swapping the WAV changes the pet's voice.

- **Playback:** the blip is decoded once into a `float[]`. One `WaveOut` (30 ms × 2 buffers) plays a `MixingSampleProvider` with `ReadFully = true`, wrapped in a `VolumeSampleProvider`, so a blip is just `AddMixerInput` with no device churn.
- **Spacing:** blips are at least 55 ms apart, so fast text doesn't turn into a buzz.
- **Rhythm:** the typewriter holds for 8 ticks after `. ! ?`, and for 4 after `, ; :`, when a space follows.
- **End of talking:** talking ends on `BubbleWindow.TypingFinished`, raised when the text is fully typed or the bubble is clicked away mid-line.
- **Volume:** Mute or 25–100 % from the right-click menu, saved in `%LOCALAPPDATA%\DesktopPet\volume.txt`.
- **No sound:** with no blip file or no output device, the problem is logged and the pet talks silently.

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

- A brain **never throws for expected failures**. It returns a `PetReply` with `IsError = true` and a short, in-character `Text`. (`PetController` still catches unexpected exceptions as a safety net.)
- A brain **owns its own conversation history**.
- `Heard` is what the brain understood the user to say. It's used for logging and history.
- Honour `ct`: it's cancelled when the app closes.

### Two kinds of brain

```mermaid
flowchart LR
    W[(WAV recording)] --> A
    W --> T

    subgraph A["Audio-native brain"]
        A1[send audio to a model<br/>that understands speech] --> A2["{ heard, text }"]
    end

    subgraph T["Text-only brain"]
        T1[SpeechToText<br/>Whisper → Windows fallback] --> T2[transcript]
        T2 --> T3[any text backend<br/>CLI agent · local LLM · HTTP API]
        T3 --> T4[reply text]
    end

    A2 --> R[PetReply]
    T4 --> R
```

| Kind | Built-in example | Speech-to-text | Typical latency |
|---|---|---|---|
| Audio-native | `GeminiBrain` | done by the model, in the same request | 1–5 s |
| Text-only | `CliAgentBrain` (Claude Code, OpenCode) | `SpeechToText`, locally | STT 1–2 s + backend |
| Offline stub | `DemoBrain` | none | 1 s |

A new text-only backend (an OpenAI-compatible local server, Ollama, another CLI) only has to call `SpeechToText.TranscribeAsync(wav, ct)` and then turn the text into a reply. Nothing else in the app changes.

### Shared speech-to-text (`SpeechToText`)

```mermaid
flowchart TD
    W[(WAV)] --> Q{"PET_STT = windows<br/>or Whisper failed before?"}
    Q -- no --> E{worker running?}
    E -- no --> ST["start python -P whisper_stt.py WHISPER_MODEL<br/>wait for 'ready' (up to 5 min, first run downloads)"]
    ST -- ok --> E
    ST -- fails --> F
    E -- yes --> REQ["stdin: 4-byte length + WAV<br/>stdout: one transcript line"]
    REQ --> OUT([transcript])
    REQ -- worker died / IO error --> F
    Q -- yes --> F["System.Speech dictation (en-US)"]
    F --> OUT
```

- **One worker:** a single persistent Python process loads the model once (about 10 s for `base.en` on CPU). After that, each request takes 1–2 s. Requests are serialized with a semaphore.
- **No disk:** audio goes over stdin, so nothing is written to disk. Both paths are fully offline.
- **Fallback:** if the worker fails, the brain falls back to the Windows recognizer for the rest of the session, and the reason is logged.
- **Warm-up:** text-only brains call `SpeechToText.Warmup()` when they are created, so the model is loaded before the first question.
- **Shutdown:** `SpeechToText.Shutdown()` kills the worker on exit.

### Built-in brains

#### `GeminiBrain` (audio-native)

| Item | Value |
|---|---|
| Endpoint | `POST https://generativelanguage.googleapis.com/v1beta/models/{model}:generateContent` |
| Auth | `x-goog-api-key` header from `GEMINI_API_KEY` |
| Model | `GEMINI_MODEL`, default `gemini-2.5-flash` |
| Timeout | 30 s (`HttpClient.Timeout`) |
| History | Last 6 text turns (`user` = the transcript in `heard`, `model` = `text`) |

Environment variables are read from the process first, then from the **user** environment, so a key set with `setx` works after restarting the app, even from a terminal opened earlier.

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

The reply is read from `candidates[0].content.parts[*].text`, joined, and parsed as `{ heard, text }`. If the model ignores the schema and returns plain text, that text is used as is. History is only updated on success.

| Condition | Reply |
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

#### `CliAgentBrain` (text-only)

```mermaid
sequenceDiagram
    participant BR as CliAgentBrain
    participant STT as SpeechToText
    participant CLI as claude / opencode

    BR->>STT: TranscribeAsync(wav)
    STT-->>BR: transcript ("" → "couldn't make out any words")
    BR->>BR: find exe on PATH (resolve npm .cmd shim → real .exe)
    BR->>CLI: start in %LOCALAPPDATA%\DesktopPet\agent<br/>args: -p / run, [--continue], prompt
    CLI-->>BR: stdout (exit code)
    BR->>BR: strip ANSI + "> agent · model" header
    BR-->>BR: PetReply(transcript, reply)
```

- **Launch:** runs `claude -p <prompt>` or `opencode run <prompt>` through `ProcessStartInfo.ArgumentList`, with no shell, so spoken text is never re-parsed. For npm's `opencode.cmd` shim, the real `.exe` it points to is started instead of going through `cmd.exe`.
- **Session:** after the first successful answer, `--continue` is added. The working folder is dedicated, so this only ever resumes the pet's own session.
- **Prompt:** the persona and a "1–3 short sentences, plain text" instruction are prepended to every turn.
- **Failures:** 120 s timeout, and the process tree is killed on timeout or cancel. An agent that isn't found, exits non-zero or prints nothing becomes an in-character error line, with the details in the log.
- **Permissions:** the agent runs with its normal permission settings. Nothing skips approvals, so in non-interactive mode any tool that needs approval is denied.

#### `DemoBrain` (offline stub)

Waits 1 s (honouring the cancellation token), then returns the next of 5 canned lines in a loop. It never touches the network or the transcript. It's the fallback when the primary brain can't run, and the backup for live demos.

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

`GetFrames(prefix, facing)` returns `{prefix}_{left|right}0000, 0001, …` up to the first missing index, and caches the list. `ContentTop` records the highest drawn row across all frames and is used to aim the bubble tail at the pet's head.

### Directional frames, no mirroring

Every animation has pre-drawn `_left` and `_right` sets. `SpriteAnimator.Facing` picks the set. **The sprite is never flipped with `ScaleX = -1`**, because mirrored art puts asymmetric details (hair, accessories, text) on the wrong side.

### Animator (`SpriteAnimator`)

- `Play(state)` resolves the animation (falling back to idle), builds the play order (`frames` from pet.json, or `0..n-1`), and starts a `DispatcherTimer` at `1 / fps` (`fps` → `defaultFps` → 8).
- Calling `Play` with the current state does nothing, so the animation doesn't restart. Changing `Facing` swaps the frame set and keeps the current step.
- Looping animations wrap and raise `AnimationCompleted` once per cycle. Non-looping ones stop on the last frame and raise it once.

### Pixel-perfect scaling

- Window size = `frameWidth × scale` by `frameHeight × scale` device pixels (for example 64 × 3 = 192). WPF works in DIPs, so the size is divided by the monitor's DPI scale.
- `RenderOptions.BitmapScalingMode = NearestNeighbor` on the window and the `Image` when `pixelArt` is true. `UseLayoutRounding` and `SnapsToDevicePixels` are on.
- Every window position is rounded to a whole device pixel (`Snap`).
- `anchor: bottom-center`: the image is bottom-centered in a window of exactly the frame's scaled size, so the canvas's bottom-center is the window's bottom-center.

---

## 8. Walking and positioning

- **Placement:** at start, the window's right edge is at the work area's right edge, and its bottom is on `SystemParameters.WorkArea.Bottom`, the top of the taskbar.
- **Scheduler:** a `DispatcherTimer` fires every random 8–20 s. A walk only starts when "Allow walking" is checked and the state is `Idle`.
- **Target:** a random 100–400 px left or right, clamped to the work area. At an edge, the direction is forced away from it.
- **Movement:** a 16 ms `DispatcherTimer` moves the pet by `speedPxPerSec × dt`. `dt` is capped at 100 ms, so a stalled UI doesn't make it teleport. The position is kept as a double in device pixels and rounded on each tick.
- **End:** when the pet reaches the target, the state goes back to `Idle`. It keeps facing the way it walked.
- Any state other than `Walking` stops the movement timer immediately. Walks never happen while listening, thinking or talking.
- **Drag:** a left press stops any walk and calls `DragMove()`. On release, the window is clamped horizontally and dropped back onto the taskbar. If it moved 3 DIPs or less, the press counts as a click and toggles talking.

---

## 9. Speech bubble

`BubbleWindow` is a separate borderless, transparent, topmost window with `ShowActivated = false`, so it never steals focus and the pet window stays exactly sprite-sized.

### Layout

All math is in **bubble-art pixels** (`art = bubble.scale / dpi` DIPs each), so borders always land on whole pixels:

1. The text is measured with `MaxWidth = maxWidth − (padLeft + padRight) × art`.
2. Body width = `padL + padR + ceil(textWidth / art)`. Height is worked out the same way, and is never smaller than the two slices + 1.
3. `bubble.png` is nine-sliced **in software** at art resolution. Corners are copied, and edges and centre are stretched nearest-neighbour. The result is then drawn at `bubble.scale` with `NearestNeighbor`.
4. The tail (`bubble_tail.png`) is placed so it overlaps the body's bottom row by one art pixel.

### Placement

- **Anchor:** the pet's head, at the window's horizontal centre and `Top + ContentTop × scale`. It is updated on every `LocationChanged`, so the bubble follows the pet while it walks or is dragged.
- **Bubble:** centred on the anchor, then clamped inside the work area.
- **Tail:** placed under the anchor, but clamped between the left and right slices so it never sits on a rounded corner. Near the right screen edge, the bubble shifts left while the tail stays over the pet.

### Text and timing

| Behaviour | Rule |
|---|---|
| Font | First `.ttf` in `Assets/Fonts/` (alphabetical, `bubble.fontSize` or 24 px), otherwise Consolas (14 px). Aliased, display-mode text. |
| Typewriter | One character per `1 / typewriterCharsPerSec`, plus punctuation pauses (§5). Characters not shown yet are laid out as transparent text, so words never jump between lines while typing. |
| Events | `CharTyped(c)` for each revealed character, and `TypingFinished` when done or dismissed |
| Thinking | Animated `.` → `..` → `...` every 350 ms in a bubble sized for `...` |
| Hide | `HideLater()` waits until typing has finished, then 3 s, then a 300 ms opacity fade |
| Dismiss | Clicking the bubble fades it out immediately |

---

## 10. Global hotkey

`HotkeyManager` calls `RegisterHotKey(hwnd, id, MOD_CONTROL | MOD_ALT | MOD_NOREPEAT, VK_SPACE)` and hooks the pet window's `HwndSource` for `WM_HOTKEY`.

If another application already owns Ctrl+Alt+Space, registration fails (Win32 error 1409). The app then registers **Ctrl+Alt+Shift+Space**, updates the Talk menu's gesture text, and tells the user in the bubble. If both fail, the user is told to click the pet or use the menu. The hotkey is unregistered when the window closes.

---

## 11. Threading model

| Work | Thread |
|---|---|
| Windows, timers, state changes, bubble | UI dispatcher |
| Microphone callbacks (`DataAvailable`) | NAudio's capture thread (writes to the in-memory WAV only) |
| Brain I/O (HTTP, subprocess, STT worker pipes) | async I/O, continuation back on the UI thread |
| Windows speech recognition fallback | thread pool |
| Blip mixing and playback | NAudio `WaveOut` callback (only reads the mixer) |
| Log file writes | caller's thread, serialized with a lock |

All state changes happen on the UI thread, so `PetController` needs no locks. Brains may be called from the UI thread and must not block it.

---

## 12. Error handling

The app is built so a demo never ends in a crash:

- `App` handles `DispatcherUnhandledException` (logged, marked handled) and `TaskScheduler.UnobservedTaskException` (logged, observed).
- `PetController.ToggleTalk` wraps the whole voice flow. Unexpected failures make the pet say "Oops, I tripped! Let's try that again."
- A missing microphone, a missing key or CLI, rate limits, timeouts and network errors all become bubble messages (see the tables in [§6](#built-in-brains)).
- Degradation is graceful: no Whisper → Windows STT; no blip file → silent typing; primary brain can't run → Demo mode.
- If **Reload skin** fails, a message box shows the error and the pet keeps animating with the frames already loaded. If the bubble art fails to load, the previous bubble art is kept.
- Log: `%LOCALAPPDATA%\DesktopPet\log.txt`. It never contains the API key or audio.

---

## 13. Configuration reference

### Environment variables

| Variable | Default | Used by |
|---|---|---|
| `PET_BRAIN` | `gemini` | `MainWindow.CreateStartupBrain`: `gemini`, `claude`, `opencode` or `demo` |
| `PET_SKIN` | `teio` | `Skin.ResolveFolder` |
| `GEMINI_API_KEY` | (none) | `GeminiBrain`. If it's missing, the app starts in Demo mode. |
| `GEMINI_MODEL` | `gemini-2.5-flash` | `GeminiBrain` |
| `WHISPER_MODEL` | `base.en` | `SpeechToText` (e.g. `small.en`, `medium`) |
| `PET_STT` | (Whisper) | `windows` forces the built-in recognizer |

### Files outside the skin

| Path | Purpose |
|---|---|
| `Assets/Fonts/*.ttf` | Bubble font (first one found) |
| `Assets/Sounds/blip.wav` | Dialogue blip |
| `%LOCALAPPDATA%\DesktopPet\volume.txt` | Saved volume (0–100) |
| `%LOCALAPPDATA%\DesktopPet\agent\` | Working folder for CLI agent sessions |
| `%LOCALAPPDATA%\DesktopPet\log.txt` | Log |

### pet.json

| Field | Type | Meaning |
|---|---|---|
| `name` | string | Display name (informational) |
| `atlas` | string | Atlas XML file, default `sheet.xml` |
| `scale` | int | Integer render scale for the sprite |
| `pixelArt` | bool | Nearest-neighbour scaling everywhere |
| `anchor` | string | `bottom-center` (the only supported value) |
| `defaultFps` | number | fps when an animation has none |
| `persona` | string | Personality given to every brain (system instruction / prompt prefix) |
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
| `bubble.fontSize` | number | Text size in screen pixels (default 24 for a .ttf, 14 for Consolas). Use a multiple of the pixel font's grid. |

Animation keys: `idle`, `walk`, `listening`, `thinking`, `talking`. Unknown fields (such as `_note`) are ignored.
