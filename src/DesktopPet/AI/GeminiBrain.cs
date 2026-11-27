using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DesktopPet.AI;

/// <summary>
/// Google Gemini (generateContent) brain. Sends the voice recording as inline WAV audio and asks for
/// JSON { heard, text }. Keeps the last few text turns as conversation history.
/// The API key comes from GEMINI_API_KEY and is never logged or shown.
/// </summary>
public sealed class GeminiBrain : IPetBrain, IDisposable
{
    const int HistoryTurns = 6;
    const string Endpoint = "https://generativelanguage.googleapis.com/v1beta/models/{0}:generateContent";

    readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(30) };
    readonly string _systemInstruction;
    readonly string _model;
    readonly List<(string role, string text)> _history = [];

    public GeminiBrain(string persona)
    {
        _systemInstruction = (persona + " Reply in the same language the user spoke.").Trim();
        _model = ReadEnv("GEMINI_MODEL") ?? "gemini-2.5-flash";
    }

    public string Name => $"Gemini ({_model})";

    public static bool HasApiKey => ReadEnv("GEMINI_API_KEY") != null;

    /// <summary>Process env first, then the user env (so a fresh `setx` works without restarting the terminal).</summary>
    static string? ReadEnv(string name)
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrWhiteSpace(value))
            value = Environment.GetEnvironmentVariable(name, EnvironmentVariableTarget.User);
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    public async Task<PetReply> AskAsync(byte[]? wavAudio, string? text, CancellationToken ct)
    {
        var key = ReadEnv("GEMINI_API_KEY");
        if (key == null) return Error("I need a Gemini API key first! Set GEMINI_API_KEY, or turn on Demo mode.");

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, string.Format(Endpoint, Uri.EscapeDataString(_model)));
            request.Headers.Add("x-goog-api-key", key);
            request.Content = new StringContent(BuildRequest(wavAudio, text).ToJsonString(), Encoding.UTF8, "application/json");

            using var response = await _http.SendAsync(request, ct);
            var body = await response.Content.ReadAsStringAsync(ct);

            if (response.StatusCode == HttpStatusCode.TooManyRequests)
                return Error("Teio's tired... try again in a minute!");
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                return Error("Hmm, my API key didn't work. Can you check it?");
            if (response.StatusCode == HttpStatusCode.BadRequest && ErrorMessage(body).Contains("API key", StringComparison.OrdinalIgnoreCase))
                return Error("Hmm, my API key didn't work. Can you check it?");
            if (!response.IsSuccessStatusCode)
            {
                Log.Write($"Gemini HTTP {(int)response.StatusCode}: {ErrorMessage(body)}");
                return Error("Uh oh, my brain hiccupped. Try again?");
            }

            var reply = ParseReply(body);
            if (reply == null) return Error("I lost my train of thought... say that again?");

            Remember("user", string.IsNullOrWhiteSpace(reply.Heard) ? text ?? "(voice message)" : reply.Heard);
            Remember("model", reply.Text);
            return reply;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Error("That took too long... let's try again!");
        }
        catch (HttpRequestException)
        {
            return Error("I can't reach the internet right now!");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Write($"Gemini error: {ex.GetType().Name}");
            return Error("Uh oh, something went wrong. Try again?");
        }
    }

    JsonObject BuildRequest(byte[]? wavAudio, string? text)
    {
        var contents = new JsonArray();
        foreach (var (role, turn) in _history.TakeLast(HistoryTurns))
            contents.Add(new JsonObject { ["role"] = role, ["parts"] = new JsonArray(new JsonObject { ["text"] = turn }) });

        var parts = new JsonArray();
        if (wavAudio is { Length: > 0 })
        {
            parts.Add(new JsonObject
            {
                ["inline_data"] = new JsonObject { ["mime_type"] = "audio/wav", ["data"] = Convert.ToBase64String(wavAudio) },
            });
            parts.Add(new JsonObject { ["text"] = "Respond to this voice message." });
        }
        if (!string.IsNullOrWhiteSpace(text)) parts.Add(new JsonObject { ["text"] = text });
        contents.Add(new JsonObject { ["role"] = "user", ["parts"] = parts });

        return new JsonObject
        {
            ["systemInstruction"] = new JsonObject { ["parts"] = new JsonArray(new JsonObject { ["text"] = _systemInstruction }) },
            ["contents"] = contents,
            ["generationConfig"] = new JsonObject
            {
                ["responseMimeType"] = "application/json",
                ["responseSchema"] = new JsonObject
                {
                    ["type"] = "OBJECT",
                    ["properties"] = new JsonObject
                    {
                        ["heard"] = new JsonObject { ["type"] = "STRING" },
                        ["text"] = new JsonObject { ["type"] = "STRING" },
                    },
                    ["required"] = new JsonArray("heard", "text"),
                },
            },
        };
    }

    static PetReply? ParseReply(string body)
    {
        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("candidates", out var candidates) || candidates.GetArrayLength() == 0) return null;
        if (!candidates[0].TryGetProperty("content", out var content) || !content.TryGetProperty("parts", out var parts)) return null;

        var sb = new StringBuilder();
        foreach (var part in parts.EnumerateArray())
            if (part.TryGetProperty("text", out var t)) sb.Append(t.GetString());
        var raw = sb.ToString().Trim();
        if (raw.Length == 0) return null;

        try
        {
            using var json = JsonDocument.Parse(raw);
            var heard = json.RootElement.TryGetProperty("heard", out var h) ? h.GetString() ?? "" : "";
            var text = json.RootElement.TryGetProperty("text", out var x) ? x.GetString() ?? "" : "";
            return string.IsNullOrWhiteSpace(text) ? null : new PetReply(heard.Trim(), text.Trim());
        }
        catch (JsonException)
        {
            return new PetReply("", raw); // model ignored the schema: just say what it wrote
        }
    }

    void Remember(string role, string text)
    {
        _history.Add((role, text));
        if (_history.Count > HistoryTurns) _history.RemoveRange(0, _history.Count - HistoryTurns);
    }

    /// <summary>The error.message field of a Gemini error response (contains no secrets).</summary>
    static string ErrorMessage(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            return doc.RootElement.GetProperty("error").GetProperty("message").GetString() ?? "";
        }
        catch (Exception) { return ""; }
    }

    static PetReply Error(string message) => new("", message, IsError: true);

    public void Dispose() => _http.Dispose();
}
