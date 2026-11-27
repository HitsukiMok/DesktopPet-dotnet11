namespace DesktopPet.AI;

/// <summary>
/// A pet "brain": turns what the user said into a reply. Each brain keeps its own conversation history.
///
/// Brains that understand audio (Gemini) receive the recording through <c>wavAudio</c>.
/// Future brains, e.g. an OpenAI-compatible local agent server, would get their input through
/// <c>text</c> instead, after speech-to-text runs elsewhere.
/// </summary>
public interface IPetBrain
{
    string Name { get; }

    Task<PetReply> AskAsync(byte[]? wavAudio, string? text, CancellationToken ct);
}

/// <param name="Heard">What the brain understood the user said (a transcript for audio input).</param>
/// <param name="Text">What the pet says back.</param>
/// <param name="IsError">True when Text is a friendly error line rather than a real answer.</param>
public record PetReply(string Heard, string Text, bool IsError = false);
