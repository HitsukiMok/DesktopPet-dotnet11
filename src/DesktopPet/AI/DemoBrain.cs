namespace DesktopPet.AI;

/// <summary>
/// Offline backup brain for live demos: no API, just cycles canned Teio-style replies
/// after a short "thinking" pause, so animations, bubble and voice all still work.
/// </summary>
public sealed class DemoBrain : IPetBrain
{
    static readonly string[] Replies =
    [
        "Hehe, leave it to me! The invincible Teio is here to help you today!",
        "Ooh, good question! I think you should take a little break and stretch, just like before a big race!",
        "You're doing great! Keep going and you'll win for sure, I just know it!",
        "Hmm, let me think... Yep! The answer is to believe in yourself, just like Teio does!",
        "Wanna race later? Just kidding! But seriously, drink some water, okay?",
    ];

    readonly List<(string heard, string text)> _history = [];
    int _next;

    public string Name => "Demo";

    public async Task<PetReply> AskAsync(byte[]? wavAudio, string? text, CancellationToken ct)
    {
        await Task.Delay(TimeSpan.FromSeconds(1), ct);
        var reply = Replies[_next];
        _next = (_next + 1) % Replies.Length;

        var heard = string.IsNullOrWhiteSpace(text) ? "(voice message)" : text;
        _history.Add((heard, reply));
        if (_history.Count > 6) _history.RemoveAt(0);
        return new PetReply(heard, reply);
    }
}
