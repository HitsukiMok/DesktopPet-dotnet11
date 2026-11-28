using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Speech.Recognition;
using System.Text;

namespace DesktopPet.Audio;

/// <summary>
/// Offline speech-to-text for text-only brains.
/// Uses OpenAI Whisper (local Python, `pip install openai-whisper`) through a persistent worker
/// process that loads the model once, and falls back to the built-in Windows recognizer
/// (System.Speech dictation, en-US) when Python/Whisper isn't available.
/// WHISPER_MODEL picks the model (default base.en). PET_STT=windows forces the built-in recognizer.
/// </summary>
public static class SpeechToText
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static readonly object Sync = new();
    static Process? _worker;
    static Task<bool>? _ready;
    static bool _whisperFailed;

    static bool UseWhisper => !_whisperFailed &&
        !string.Equals(Environment.GetEnvironmentVariable("PET_STT")?.Trim(), "windows", StringComparison.OrdinalIgnoreCase);

    /// <summary>Starts loading Whisper in the background so the first question isn't slow.</summary>
    public static void Warmup()
    {
        if (UseWhisper) _ = Task.Run(() => EnsureWorkerAsync());
    }

    /// <summary>Transcribes a WAV recording. Returns "" when nothing was recognized.</summary>
    public static async Task<string> TranscribeAsync(byte[] wav, CancellationToken ct)
    {
        if (UseWhisper)
        {
            await Gate.WaitAsync(ct);
            try
            {
                if (await EnsureWorkerAsync())
                {
                    var stdin = _worker!.StandardInput.BaseStream;
                    await stdin.WriteAsync(BitConverter.GetBytes(wav.Length), ct);
                    await stdin.WriteAsync(wav, ct);
                    await stdin.FlushAsync(ct);
                    var line = await _worker.StandardOutput.ReadLineAsync(ct);
                    if (line != null) return line.Trim();
                    Log.Write("Whisper worker exited: using Windows speech recognition.");
                    StopWorker();
                    _whisperFailed = true;
                }
            }
            catch (OperationCanceledException)
            {
                StopWorker(); // a half-sent request would desync the protocol
                throw;
            }
            catch (IOException ex)
            {
                Log.Write($"Whisper worker failed: {ex.Message}");
                StopWorker();
                _whisperFailed = true;
            }
            finally { Gate.Release(); }
        }
        return await WindowsTranscribeAsync(wav, ct);
    }

    static Task<bool> EnsureWorkerAsync()
    {
        lock (Sync)
        {
            if (_worker is { HasExited: false } && _ready != null) return _ready;
            return _ready = StartWorkerAsync();
        }
    }

    static async Task<bool> StartWorkerAsync()
    {
        var script = Sprites.Skin.AppDirAndParents()
            .Select(d => Path.Combine(d, "whisper_stt.py"))
            .FirstOrDefault(File.Exists);
        if (script == null) { Log.Write("whisper_stt.py not found: using Windows speech recognition."); _whisperFailed = true; return false; }

        var model = Environment.GetEnvironmentVariable("WHISPER_MODEL")?.Trim();
        var psi = new ProcessStartInfo("python")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("-P"); // don't put the working folder on sys.path
        psi.ArgumentList.Add(script);
        psi.ArgumentList.Add(string.IsNullOrEmpty(model) ? "base.en" : model);
        try
        {
            var p = Process.Start(psi)!;
            p.ErrorDataReceived += (_, _) => { }; // drain warnings so the pipe never fills
            p.BeginErrorReadLine();
            _worker = p;
            // The first run downloads the model (~140 MB for base.en), so be generous.
            var ready = await p.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(5));
            if (ready == "ready") { Log.Write($"Whisper ready ({psi.ArgumentList[^1]})."); return true; }
            Log.Write($"Whisper didn't start (exit {(p.HasExited ? p.ExitCode : -1)}): is openai-whisper installed? Using Windows speech recognition.");
        }
        catch (Exception ex) when (ex is Win32Exception or TimeoutException or IOException)
        {
            Log.Write($"Whisper unavailable ({ex.Message}): using Windows speech recognition.");
        }
        StopWorker();
        _whisperFailed = true;
        return false;
    }

    static void StopWorker()
    {
        try { if (_worker is { HasExited: false }) _worker.Kill(entireProcessTree: true); } catch { /* already gone */ }
        _worker?.Dispose();
        _worker = null;
        _ready = null;
    }

    /// <summary>Kills the Whisper worker (app exit).</summary>
    public static void Shutdown() => StopWorker();

    static Task<string> WindowsTranscribeAsync(byte[] wav, CancellationToken ct) => Task.Run(() =>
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
