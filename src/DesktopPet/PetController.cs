namespace DesktopPet;

public enum PetState { Idle, Walking, Listening, Thinking, Talking }

/// <summary>Tiny state machine: holds the current state and announces changes.</summary>
public sealed class PetController
{
    public PetState State { get; private set; } = PetState.Idle;

    public event Action<PetState>? StateChanged;

    public bool IsBusy => State is PetState.Listening or PetState.Thinking or PetState.Talking;

    public void SetState(PetState state)
    {
        if (State == state) return;
        State = state;
        StateChanged?.Invoke(state);
    }
}
