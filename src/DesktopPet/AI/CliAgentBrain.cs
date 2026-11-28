using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using DesktopPet.Audio;

namespace DesktopPet.AI;

/// <summary>
/// Uses a local coding-agent CLI (Claude Code or OpenCode) as the brain. The voice recording is
/// transcribed offline first, because these CLIs only take text. Each call runs one non-interactive
/// turn in a dedicated working folder, so "continue" only ever resumes the pet's own conversation.
/// The agent runs with its normal permission settings: nothing here skips approvals.
/// </summary>
public sealed partial class CliAgentBrain : IPetBrain
{
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(120);

    readonly string _tool;      // "claude" or "opencode"
    readonly string _persona;
    readonly string _workDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopPet", "agent");
    bool _started;

    public CliAgentBrain(string tool, string persona)
    {
        _tool = tool;
        _persona = persona.Trim();
        Directory.CreateDirectory(_workDir);
        SpeechToText.Warmup();
    }

    public string Name => _tool == "claude" ? "Claude Code" : "OpenCode";

    public async Task<PetReply> AskAsync(byte[]? wavAudio, string? text, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(text) && wavAudio != null)
        {
            try { text = await SpeechToText.TranscribeAsync(wavAudio, ct); }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Log.Write($"Speech recognition failed: {ex.Message}");
                return Error("My ears aren't working... is Windows speech recognition installed?");
            }
        }
        if (string.IsNullOrWhiteSpace(text))
            return new PetReply("", "Huh? I couldn't make out any words. Try again a bit louder!", true);

        var exe = FindExecutable(_tool);
        if (exe == null)
        {
            Log.Write($"'{_tool}' was not found on PATH.");
            return Error($"I can't find {Name} on this PC. Is it installed?");
        }

        var prompt =
            $"{_persona}\nYou are talking out loud through a desktop pet. Reply with only what you would say, " +
            "in 1 to 3 short sentences, plain text, no markdown, no code. Reply in the user's language.\n\n" +
            $"The user said: {text}";

        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = _workDir,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        if (_tool == "claude") psi.ArgumentList.Add("-p");
        else psi.ArgumentList.Add("run");
        if (_started) psi.ArgumentList.Add("--continue");
        psi.ArgumentList.Add(prompt);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        using var process = new Process { StartInfo = psi };
        try
        {
            process.Start();
            process.StandardInput.Close();
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            await process.WaitForExitAsync(timeout.Token);
            var output = Clean(await stdout);

            if (process.ExitCode != 0 || output.Length == 0)
            {
                Log.Write($"{Name} exited with {process.ExitCode}: {Truncate(Clean(await stderr))}");
                return Error($"{Name} didn't answer me... check the log!");
            }
            _started = true;
            return new PetReply(text, output);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.Write($"{Name} timed out after {Timeout.TotalSeconds} s.");
            return Error("That took too long... let's try again!");
        }
        catch (Win32Exception ex)
        {
            Log.Write($"Could not start {exe}: {ex.Message}");
            return Error($"I couldn't start {Name}...");
        }
        finally
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); } catch { /* already gone */ }
        }

        PetReply Error(string line) => new(text ?? "", line, true);
    }

    static PetReply Error(string line) => new("", line, true);

    /// <summary>
    /// Finds name.exe on PATH. npm installs (OpenCode) only put a .cmd shim there; running that would go
    /// through cmd.exe, which re-parses the spoken text, so the real .exe the shim points to is used instead.
    /// </summary>
    static string? FindExecutable(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (dir.Length == 0) continue;
            var exe = Path.Combine(dir, name + ".exe");
            if (File.Exists(exe)) return exe;
            var cmd = Path.Combine(dir, name + ".cmd");
            if (!File.Exists(cmd)) continue;
            var m = ShimTarget().Match(File.ReadAllText(cmd));
            if (!m.Success) continue;
            var target = Path.GetFullPath(Path.Combine(dir, m.Groups[1].Value.TrimStart('\\')));
            if (File.Exists(target)) return target;
        }
        return null;
    }

    /// <summary>Drops ANSI colors and OpenCode's "> agent · model" header line.</summary>
    static string Clean(string s) => string.Join("\n", Ansi().Replace(s, "")
        .Split('\n').Where(l => !l.TrimStart().StartsWith("> "))).Trim();
    static string Truncate(string s) => s.Length > 500 ? s[..500] : s;

    [GeneratedRegex(@"""%dp0%\\?([^""]+?\.exe)""", RegexOptions.IgnoreCase)]
    private static partial Regex ShimTarget();

    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]")]
    private static partial Regex Ansi();
}
