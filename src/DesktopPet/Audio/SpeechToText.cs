using System.Globalization;
using System.IO;
using System.Speech.Recognition;

namespace DesktopPet.Audio;

/// <summary>Offline speech-to-text with the built-in Windows recognizer (System.Speech dictation, en-US).</summary>
public static class SpeechToText
{
    /// <summary>Transcribes a WAV recording. Returns "" when nothing was recognized.</summary>
    public static Task<string> TranscribeAsync(byte[] wav, CancellationToken ct) => Task.Run(() =>
    {
        using var engine = new SpeechRecognitionEngine(new CultureInfo("en-US"));
        engine.LoadGrammar(new DictationGrammar());
        using var stream = new MemoryStream(wav);
        engine.SetInputToWaveStream(stream);

        var words = new List<string>();
        var done = new TaskCompletionSource();
        engine.SpeechRecognized += (_, e) => words.Add(e.Result.Text);
        engine.RecognizeCompleted += (_, _) => done.TrySetResult();
        using var reg = ct.Register(engine.RecognizeAsyncCancel);
        engine.RecognizeAsync(RecognizeMode.Multiple);
        done.Task.Wait(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        return string.Join(" ", words).Trim();
    }, ct);
}
