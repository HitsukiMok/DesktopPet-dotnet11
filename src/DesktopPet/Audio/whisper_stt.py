# Persistent Whisper worker for the desktop pet.
# Loads the model once, prints "ready", then for each request reads a 4-byte little-endian length
# plus a 16 kHz mono 16-bit WAV from stdin and prints the transcript as one line.
# Usage: python -P whisper_stt.py <model>
import io, struct, sys, wave
import numpy as np
import whisper

model = whisper.load_model(sys.argv[1] if len(sys.argv) > 1 else "base.en")
out = io.TextIOWrapper(sys.stdout.buffer, encoding="utf-8", line_buffering=True)
stdin = sys.stdin.buffer
print("ready", file=out)

while header := stdin.read(4):
    data = stdin.read(struct.unpack("<I", header)[0])
    with wave.open(io.BytesIO(data)) as w:
        audio = np.frombuffer(w.readframes(w.getnframes()), np.int16).astype(np.float32) / 32768
    text = model.transcribe(audio, fp16=False, condition_on_previous_text=False,
                            initial_prompt="Hey Teio! Tokai Teio.")["text"]
    print(" ".join(text.split()), file=out)
