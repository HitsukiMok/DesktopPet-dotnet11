using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace DesktopPet.Audio;

/// <summary>
/// Undertale-style dialogue voice: a short blip for each letter the bubble types.
/// The blip is Assets/Sounds/blip.wav (next to the exe or any parent folder). With no file or no
/// output device the pet just talks silently.
/// </summary>
public sealed class Voice : IDisposable
{
    static readonly TimeSpan MinGap = TimeSpan.FromMilliseconds(55); // don't stack blips on fast text

    readonly WaveOut? _out;
    readonly MixingSampleProvider? _mixer;
    readonly VolumeSampleProvider? _volume;
    readonly float[] _blip = [];
    readonly Stopwatch _sinceBlip = Stopwatch.StartNew();

    public Voice()
    {
        var path = Sprites.Skin.AppDirAndParents()
            .Select(d => Path.Combine(d, "Assets", "Sounds", "blip.wav"))
            .FirstOrDefault(File.Exists);
        if (path == null) { Log.Write("Assets/Sounds/blip.wav not found: talking silently."); return; }
        try
        {
            using var reader = new WaveFileReader(path);
            var samples = reader.ToSampleProvider();
            var all = new List<float>();
            var buffer = new float[4096];
            for (int n; (n = samples.Read(buffer)) > 0;) all.AddRange(buffer.AsSpan(0, n));
            _blip = [.. all];

            _mixer = new MixingSampleProvider(samples.WaveFormat) { ReadFully = true };
            _volume = new VolumeSampleProvider(_mixer);
            _out = new WaveOut { BufferMilliseconds = 30, NumberOfBuffers = 2 };
            _out.Init(_volume);
            _out.Play();
        }
        catch (Exception ex)
        {
            Log.Write($"Voice unavailable: {ex.Message}");
            _out?.Dispose();
            _out = null;
        }
    }

    /// <summary>0..1</summary>
    public float Volume
    {
        get => _volume?.Volume ?? 1;
        set { if (_volume != null) _volume.Volume = Math.Clamp(value, 0, 1); }
    }

    /// <summary>Called for each typed character. Spaces and punctuation stay quiet.</summary>
    public void OnChar(char c)
    {
        if (_mixer == null || !char.IsLetterOrDigit(c) || _sinceBlip.Elapsed < MinGap) return;
        _sinceBlip.Restart();
        _mixer.AddMixerInput(new Blip(_blip, _mixer.WaveFormat));
    }

    public void Dispose() => _out?.Dispose();

    sealed class Blip(float[] data, WaveFormat format) : ISampleProvider
    {
        int _pos;
        public WaveFormat WaveFormat => format;
        public int Read(Span<float> buffer)
        {
            var n = Math.Min(buffer.Length, data.Length - _pos);
            data.AsSpan(_pos, n).CopyTo(buffer);
            _pos += n;
            return n;
        }
    }
}
