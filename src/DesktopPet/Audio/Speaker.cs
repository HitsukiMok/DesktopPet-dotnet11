using System.Speech.Synthesis;
using System.Windows.Threading;

namespace DesktopPet.Audio;

/// <summary>
/// Text-to-speech with System.Speech. Speech runs off the UI thread; SpeakStarted / SpeakCompleted
/// are raised on the UI dispatcher. If TTS is unavailable it still raises both events,
/// timed roughly to the text length, so the bubble and animations keep working.
/// </summary>
public sealed class Speaker : IDisposable
{
    readonly Dispatcher _ui;
    readonly Task<SpeechSynthesizer?> _synth;
    int _generation;

    public event Action? SpeakStarted;
    public event Action? SpeakCompleted;

    public Speaker(Dispatcher ui)
    {
        _ui = ui;
        _synth = Task.Run(CreateSynth);
    }

    static SpeechSynthesizer? CreateSynth()
    {
        try
        {
            var synth = new SpeechSynthesizer();
            synth.SetOutputToDefaultAudioDevice();
            var female = synth.GetInstalledVoices()
                .Where(v => v.Enabled && v.VoiceInfo?.Gender == VoiceGender.Female)
                .OrderByDescending(v => v.VoiceInfo.Culture?.Name.StartsWith("en", StringComparison.OrdinalIgnoreCase) == true)
                .FirstOrDefault();
            if (female?.VoiceInfo.Name is { } voice) synth.SelectVoice(voice);
            synth.Rate = 1; // slightly faster and perkier than default
            return synth;
        }
        catch (Exception ex)
        {
            Log.Write($"TTS unavailable: {ex.Message}");
            return null;
        }
    }

    public void Speak(string text)
    {
        var generation = Interlocked.Increment(ref _generation);
        _ = Task.Run(async () =>
        {
            var synth = await _synth;
            synth?.SpeakAsyncCancelAll();
            Raise(SpeakStarted, generation);
            try
            {
                if (synth != null)
                {
                    var done = new TaskCompletionSource();
                    Prompt? prompt = null;
                    void OnCompleted(object? s, SpeakCompletedEventArgs e) { if (e.Prompt == prompt) done.TrySetResult(); }
                    synth.SpeakCompleted += OnCompleted;
                    try
                    {
                        prompt = synth.SpeakAsync(text);
                        await done.Task;
                    }
                    finally { synth.SpeakCompleted -= OnCompleted; }
                }
                else
                {
                    await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(text.Length / 15.0, 1.5, 12)));
                }
            }
            catch (Exception ex)
            {
                Log.Write($"TTS failed: {ex.Message}");
            }
            Raise(SpeakCompleted, generation);
        });
    }

    /// <summary>Cuts off any speech in progress.</summary>
    public void Stop()
    {
        Interlocked.Increment(ref _generation);
        if (_synth.IsCompletedSuccessfully) _synth.Result?.SpeakAsyncCancelAll();
    }

    void Raise(Action? handler, int generation) =>
        _ui.BeginInvoke(() => { if (generation == _generation) handler?.Invoke(); });

    public void Dispose()
    {
        Stop();
        if (_synth.IsCompletedSuccessfully) _synth.Result?.Dispose();
    }
}
