# Creating Your Own Agent Desktop Pet

This guide shows how to turn **Desktop Pet with dotnet 11** into *your* pet: your own character art, your own personality, and if you like, your own AI brain. You can do the first two without writing any C#.

- [1. What makes a pet](#1-what-makes-a-pet)
- [2. Create the skin folder](#2-create-the-skin-folder)
- [3. Draw the animations](#3-draw-the-animations)
- [4. Pack the sprite sheet (Sparrow atlas)](#4-pack-the-sprite-sheet-sparrow-atlas)
- [5. Write pet.json](#5-write-petjson)
- [6. Make the speech bubble](#6-make-the-speech-bubble)
- [7. Give it a personality](#7-give-it-a-personality)
- [8. Test and tune](#8-test-and-tune)
- [9. Add your own AI brain (C#)](#9-add-your-own-ai-brain-c)
- [10. Sharing your pet](#10-sharing-your-pet)
- [Checklist](#checklist)

---

## 1. What makes a pet

A pet is a **skin folder** plus a **brain**:

```
skins/<your-pet>/
├── sheet.png         every animation frame, packed into one image
├── sheet.xml         where each frame is in sheet.png (Sparrow format)
├── pet.json          animations, scale, persona, bubble settings
├── bubble.png        speech bubble body (nine-slice)
└── bubble_tail.png   speech bubble tail
```

The brain is any class implementing `IPetBrain`. Gemini and an offline demo brain are built in. See [§9](#9-add-your-own-ai-brain-c) to add another.

How the app uses all this is described in [ARCHITECTURE.md](ARCHITECTURE.md).

---

## 2. Create the skin folder

Create a folder next to the existing one, e.g. `Assets/skins/mypet/`, and start by copying `bubble.png` and `bubble_tail.png` from `Assets/skins/teio/`, so you have a working bubble straight away.

Then point the app at it:

```powershell
$env:PET_SKIN = "mypet"
dotnet run --project src/DesktopPet
```

> **Licensing:** only commit art you made or are allowed to redistribute. The repo's `.gitignore` excludes everything under `skins/` except the bubble art. If your art is original and you want to commit it, add `!` exceptions for your files there.

---

## 3. Draw the animations

### Canvas rules

| Rule | Why |
|---|---|
| Every frame uses the **same canvas size** (Teio: 64 × 64) | The window is sized from it, and a fixed canvas stops frames jittering |
| Draw the character **standing at the bottom-centre** of the canvas, feet on the same row in every frame | `anchor: bottom-center` puts the canvas bottom on the taskbar |
| Leave some empty space at the top | The bubble tail points at the top of the highest frame |
| Hard pixel edges and full or zero alpha | It is scaled nearest-neighbour with no smoothing |
| Draw at 1×. The app scales it up. | `scale` in pet.json (e.g. 3 → 192 px on screen) |

### Required animations

Each animation needs a **left-facing** and a **right-facing** version. The app **never mirrors** the sprite, so asymmetric details (hair parts, badges, an eye patch) stay correct. If your character is perfectly symmetric, you can export a mirrored copy as the other direction.

| Animation (pet.json key) | Used when | Suggested frames |
|---|---|---|
| `idle` | Standing around (the default) | 2–4, subtle breathing or blinking |
| `walk` | Wandering along the taskbar | 4–8, a full walk cycle |
| `listening` | Recording your voice | 2–4, leaning in, ear twitch |
| `thinking` | Waiting for the AI | 2–4. It may reuse the listening frames. |
| `talking` | Speaking the reply | 2–4, mouth open/closed |

Only `idle` is strictly required. Any missing animation falls back to `idle`.

### Frame naming

Frames are named `{prefix}_{left|right}{4-digit index}`, starting at `0000` with no gaps:

```
stand_left0000  stand_left0001  ...  stand_right0000 ...
walk_left0000   ...  walk_left0005   walk_right0000 ... walk_right0005
listen_left0000 ...
talk_left0000   ...
```

The prefix is what you reference in `pet.json`. Several animations can share one prefix (Teio's `thinking` reuses `listen`).

---

## 4. Pack the sprite sheet (Sparrow atlas)

The app reads the **Sparrow** atlas format, the one used by Friday Night Funkin' and HaxeFlixel. Most texture packers can export it:

- **Free Texture Packer**: choose the *Sparrow* / *Starling* export.
- **TexturePacker**: choose the *Sparrow/Starling* data format.
- **Adobe Animate**: *Generate Sprite Sheet* → data format *Starling* / *Sparrow*.
- Any script that writes the XML below.

Enable **trimming** if your packer supports it. The app un-trims frames using `frameX` / `frameY`.

### sheet.xml format

```xml
<?xml version="1.0" encoding="utf-8"?>
<TextureAtlas imagePath="sheet.png">
  <SubTexture name="stand_left0000"
              x="0" y="0" width="26" height="47"
              frameX="-21" frameY="-17" frameWidth="64" frameHeight="64"/>
  <!-- one SubTexture per frame -->
</TextureAtlas>
```

| Attribute | Meaning |
|---|---|
| `x`, `y`, `width`, `height` | The trimmed rectangle inside `sheet.png` |
| `frameX`, `frameY` | Offset of the original canvas relative to the trimmed image (usually ≤ 0). The trimmed pixels are drawn at `(-frameX, -frameY)` on the canvas. |
| `frameWidth`, `frameHeight` | The original canvas size (64 × 64) |

If a sprite isn't trimmed, leave out `frameX/frameY/frameWidth/frameHeight`. They default to `0, 0, width, height`.

> **Note:** all frames should share the same `frameWidth × frameHeight`. The window size is taken from the first frame.

---

## 5. Write pet.json

Start from this template:

```json
{
  "name": "My Pet",
  "atlas": "sheet.xml",
  "scale": 3,
  "pixelArt": true,
  "anchor": "bottom-center",
  "defaultFps": 8,
  "persona": "You are Mochi, a sleepy but kind desktop cat. Reply in 1 to 3 short sentences that are easy to say out loud, with no markdown, emojis or lists.",
  "animations": {
    "idle":      { "prefix": "stand",  "fps": 6,  "loop": true },
    "walk":      { "prefix": "walk",   "fps": 10, "loop": true, "speedPxPerSec": 60 },
    "listening": { "prefix": "listen", "fps": 6,  "loop": true, "frames": [0, 0, 1, 2, 1] },
    "thinking":  { "prefix": "listen", "fps": 4,  "loop": true, "frames": [0, 3, 0, 3] },
    "talking":   { "prefix": "talk",   "fps": 8,  "loop": true, "frames": [0, 1, 2, 1] }
  },
  "bubble": {
    "image": "bubble.png",
    "slice": [6, 6, 6, 6],
    "tail": "bubble_tail.png",
    "scale": 2,
    "textColor": "#000000",
    "padding": [8, 6, 8, 6],
    "maxWidth": 220,
    "typewriterCharsPerSec": 40
  }
}
```

### Field reference

| Field | Notes |
|---|---|
| `scale` | Whole numbers only (2, 3, 4…), so every art pixel becomes an exact square |
| `pixelArt` | `true` = nearest-neighbour everywhere. Use `false` only for smooth, non-pixel art. |
| `defaultFps` | Used when an animation has no `fps` |
| `animations.*.prefix` | Frame name prefix from sheet.xml, without `_left`/`_right` |
| `animations.*.frames` | Optional play order of indices. You can repeat indices to hold a frame (`[0,0,0,1]`). Without it, every frame plays in order. |
| `animations.*.loop` | `false` stops on the last frame |
| `animations.walk.speedPxPerSec` | Screen pixels per second. Around 20 × `scale` looks natural. |
| `persona` | The system prompt for the AI. See [§7](#7-give-it-a-personality). |
| `bubble.*` | See [§6](#6-make-the-speech-bubble) |

Unknown fields are ignored, so you can leave notes like `"_note": "..."` in the file.

---

## 6. Make the speech bubble

### bubble.png (nine-slice)

A small image (Teio's is 18 × 18) whose **corners stay fixed** while the **edges and centre stretch**:

```
┌────┬──────┬────┐
│ TL │ top  │ TR │  ← slice[1] px tall
├────┼──────┼────┤
│left│centre│rght│  ← stretched to fit the text
├────┼──────┼────┤
│ BL │bottom│ BR │  ← slice[3] px tall
└────┴──────┴────┘
  ↑ slice[0]   ↑ slice[2] px wide
```

- `slice` = `[left, top, right, bottom]` border sizes in pixels of the source image.
- Keep the edge rows and columns uniform along their length, so they stretch cleanly.
- `padding` = space between the border and the text, in **unscaled** bubble pixels.

### bubble_tail.png

A small image (Teio's is 8 × 8) of the pointer. It is drawn under the bubble, **overlapping the bubble's bottom row by one pixel**, so draw its top row in the same colours as the bubble's bottom border (or leave it transparent there) for a seamless join.

### Text

- `textColor` is any WPF colour string (`#000000`, `#3B2A1A`, `Black`).
- The font is the first `.ttf` in `Assets/Fonts/`. A pixel font matches pixel art best.
- `maxWidth` (screen pixels) controls where lines wrap. `typewriterCharsPerSec` controls typing speed. `fontSize` (screen pixels, optional) sets the text size: pixel fonts only look crisp at a multiple of their pixel grid (for Determination: 12, 24 or 36).

---

## 7. Give it a personality

`persona` is sent to the model as the system instruction, with " Reply in the same language the user spoke." appended. Good personas:

- **Name the character** and give 2–3 personality traits.
- **Keep answers short:** "1 to 3 short sentences". Long replies make huge bubbles and long speeches.
- **Make them speakable:** "no markdown, emojis or lists". They look odd in a small pixel bubble.
- Add catchphrases or speech quirks if you like, but stay helpful.

```text
You are Pixel, an upbeat robot desktop assistant who loves puns. Reply helpfully in
1 to 3 short sentences that are easy to say out loud, with no markdown, emojis or lists.
```

For offline demos, also edit the canned lines in `src/DesktopPet/AI/DemoBrain.cs` to match your character.

---

## 8. Test and tune

1. Run with your skin: `$env:PET_SKIN="mypet"; dotnet run --project src/DesktopPet`.
2. Right-click → **Say hi** to check the bubble.
3. Edit `pet.json` (fps, frames, padding…), save, then right-click → **Reload skin**. No restart needed.
4. Wait for a walk, or watch both directions to verify the left and right frames.
5. Turn on **Demo mode** to run through listening → thinking → talking without an API key.

| Problem | Likely cause |
|---|---|
| "Could not load the pet skin" | `pet.json` missing or invalid JSON, or `atlas` points to a missing file |
| Character jitters between frames | Frames don't share the same canvas, or `frameX/frameY` are wrong |
| Character floats above the taskbar | Empty rows below the feet in your canvas |
| Animation shows idle instead | Wrong `prefix`, or frames not numbered from `0000` with no gaps |
| Only one direction animates | `_left` or `_right` frames missing for that prefix |
| Blurry sprite | `pixelArt` is `false` or `scale` isn't a whole number |
| Gaps or seams in the bubble | `slice` doesn't match the art, or the tail's top row doesn't match the bubble border |

---

## 9. Add your own AI brain (C#)

Brains implement one interface (`src/DesktopPet/AI/IPetBrain.cs`):

```csharp
public interface IPetBrain
{
    string Name { get; }
    Task<PetReply> AskAsync(byte[]? wavAudio, string? text, CancellationToken ct);
}

public record PetReply(string Heard, string Text, bool IsError = false);
```

### Rules for a brain

1. **Don't throw for expected failures.** Return `new PetReply("", "A short friendly line", IsError: true)`. The text is spoken and shown as-is.
2. **Keep your own history.** `PetController` doesn't store conversations.
3. **Keep replies short and speakable.**
4. Respect `ct`, and use your own timeout for network calls (Gemini uses 30 s).
5. Never log secrets.

`wavAudio` is a 16 kHz, 16-bit, mono WAV. Audio-capable models can take it directly. Text-only backends (for example an OpenAI-compatible local agent server) need speech-to-text first. Run STT, then pass the transcript as `text`.

### Example: a minimal echo brain

```csharp
namespace DesktopPet.AI;

public sealed class EchoBrain : IPetBrain
{
    public string Name => "Echo";

    public async Task<PetReply> AskAsync(byte[]? wavAudio, string? text, CancellationToken ct)
    {
        await Task.Delay(500, ct);
        var seconds = (wavAudio?.Length ?? 0) / 32000.0;
        return new PetReply("(voice)", $"You talked for {seconds:0.0} seconds!");
    }
}
```

### Wiring it in

Brain selection lives in `MainWindow.CreateStartupBrain()`:

```csharp
IPetBrain CreateStartupBrain()
{
    var choice = Environment.GetEnvironmentVariable("PET_BRAIN")?.Trim().ToLowerInvariant();
    if (choice == "demo") return _demoBrain;
    if (choice == "echo") return new EchoBrain();   // ← add your brain here
    ...
}
```

Then run with `$env:PET_BRAIN="echo"`. `PetController` only ever talks to `IPetBrain`, so nothing else needs to change: animations, bubble, dialogue blips and error handling all work as they are.

### Ideas

- **Local LLM:** POST the transcript to an OpenAI-compatible `/v1/chat/completions` endpoint (Ollama, LM Studio, llama.cpp server).
- **Agent with tools:** have the brain call your own agent server that can check calendars, run scripts, and so on, and return a short spoken summary.
- **Keyword brain:** offline, rule-based answers for kiosks.

---

## 10. Sharing your pet

- Share the **skin folder** (if the art is yours to share) as a zip. Users drop it into `skins/` and set `PET_SKIN`.
- Keep the persona and bubble settings in `pet.json`, so the folder is self-contained.
- Credit artists and fonts in a `README.md` inside your skin folder.

---

## Checklist

- [ ] All frames share one canvas size, with the feet on the bottom-centre row
- [ ] `_left` and `_right` frames for every animation, numbered from `0000`
- [ ] `sheet.png` + `sheet.xml` exported in Sparrow format
- [ ] `pet.json` with `idle` at minimum, plus a short, speakable `persona`
- [ ] `bubble.png` with a `slice` that matches, and `bubble_tail.png`
- [ ] Tested with `PET_SKIN`, **Reload skin** and **Demo mode**
- [ ] Only redistributable art committed
