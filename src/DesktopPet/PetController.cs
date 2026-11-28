using DesktopPet.AI;
using DesktopPet.Audio;

namespace DesktopPet;

public enum PetState { Idle, Walking, Listening, Thinking, Talking }

/// <summary>
/// State machine for the voice flow: Idle -> Listening -> Thinking -> Talking -> Idle.
/// Talks to the AI only through <see cref="IPetBrain"/>.
/// </summary>
public sealed class PetController : IDisposable
{
    static readonly TimeSpan MinRecording = TimeSpan.FromSeconds(0.5);

    readonly AudioRecorder _recorder = new();
    public Voice Voice { get; } = new();
    readonly BubbleWindow _bubble;
    CancellationTokenSource? _askCts;

    public PetController(IPetBrain brain, BubbleWindow bubble)
    {
        Brain = brain;
        _bubble = bubble;
        _bubble.CharTyped += c => { if (State == PetState.Talking) Voice.OnChar(c); };
        _bubble.TypingFinished += OnSpeakCompleted;
    }

    public PetState State { get; private set; } = PetState.Idle;

    /// <summary>The active brain. Can be swapped at runtime (e.g. Demo mode).</summary>
    public IPetBrain Brain { get; set; }

    public event Action<PetState>? StateChanged;

    public bool IsBusy => State is PetState.Listening or PetState.Thinking or PetState.Talking;

    public void SetState(PetState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(state);
    }

    /// <summary>Hotkey / menu / click: start listening, or stop and send.</summary>
    public async void ToggleTalk()
    {
        try
        {
            switch (State)
            {
                case PetState.Idle or PetState.Walking:
                    StartListening();
                    break;
                case PetState.Talking:
                    StartListening();
                    break;
                case PetState.Listening:
                    await StopAndAskAsync();
                    break;
                case PetState.Thinking:
                    break; // already waiting for an answer
            }
        }
        catch (Exception ex)
        {
            Log.Write($"Voice flow error: {ex}");
            Say("Oops, I tripped! Let's try that again.");
        }
    }

    /// <summary>Type a line in the bubble, with a dialogue blip per letter.</summary>
    public void Say(string text)
    {
        SetState(PetState.Talking);
        _bubble.ShowMessage(text);
    }

    void StartListening()
    {
        _bubble.Dismiss();
        try
        {
            _recorder.Start();
        }
        catch (InvalidOperationException)
        {
            SetState(PetState.Idle);
            ShowAndHide("I can't hear anything... is a microphone connected and allowed?");
            return;
        }
        SetState(PetState.Listening);
    }

    async Task StopAndAskAsync()
    {
        var (wav, duration) = await _recorder.StopAsync();
        if (duration < MinRecording)
        {
            SetState(PetState.Idle);
            ShowAndHide("Huh? I didn't catch that!");
            return;
        }

        SetState(PetState.Thinking);
        _bubble.ShowThinking();

        _askCts?.Cancel();
        _askCts = new CancellationTokenSource();
        PetReply reply;
        try
        {
            reply = await Brain.AskAsync(wav, null, _askCts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex)
        {
            Log.Write($"Brain error: {ex.GetType().Name}");
            reply = new PetReply("", "Uh oh, something went wrong. Try again?", IsError: true);
        }

        if (State != PetState.Thinking) return; // interrupted meanwhile
        if (!string.IsNullOrWhiteSpace(reply.Heard)) Log.Write($"Heard: {reply.Heard}");
        Say(reply.Text);
    }

    void OnSpeakCompleted()
    {
        if (State != PetState.Talking) return;
        SetState(PetState.Idle);
        _bubble.HideLater();
    }

    void ShowAndHide(string text)
    {
        _bubble.ShowMessage(text);
        _bubble.HideLater();
    }

    public void Dispose()
    {
        _askCts?.Cancel();
        _recorder.Dispose();
        Voice.Dispose();
    }
}
