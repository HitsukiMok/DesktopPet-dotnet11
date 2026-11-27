using System.IO;
using NAudio.Wave;

namespace DesktopPet.Audio;

/// <summary>Records the default microphone as 16 kHz 16-bit mono WAV into memory.</summary>
public sealed class AudioRecorder : IDisposable
{
    static readonly WaveFormat Format = new(16000, 16, 1);

    WaveIn? _waveIn;
    MemoryStream? _buffer;
    WaveFileWriter? _writer;
    TaskCompletionSource? _stopped;
    long _bytes;

    public bool IsRecording => _waveIn != null;

    /// <summary>Starts recording. Throws InvalidOperationException if there is no usable microphone.</summary>
    public void Start()
    {
        if (IsRecording) return;
        if (WaveIn.DeviceCount == 0) throw new InvalidOperationException("No microphone found.");

        _buffer = new MemoryStream();
        _writer = new WaveFileWriter(_buffer, Format) /* NAudio 3 leaves the stream open */;
        _bytes = 0;
        _stopped = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        _waveIn = new WaveIn { WaveFormat = Format, BufferMilliseconds = 50 };
        _waveIn.DataAvailable += (_, e) =>
        {
            _writer?.Write(e.Buffer, 0, e.BytesRecorded);
            _bytes += e.BytesRecorded;
        };
        _waveIn.RecordingStopped += (_, _) => _stopped?.TrySetResult();

        try { _waveIn.StartRecording(); }
        catch (Exception ex)
        {
            Cleanup();
            throw new InvalidOperationException("Could not open the microphone.", ex);
        }
    }

    /// <summary>Stops recording and returns the WAV bytes plus the recorded duration.</summary>
    public async Task<(byte[] wav, TimeSpan duration)> StopAsync()
    {
        if (_waveIn == null || _writer == null || _buffer == null) return ([], TimeSpan.Zero);

        _waveIn.StopRecording();
        await Task.WhenAny(_stopped!.Task, Task.Delay(1000));

        _writer.Dispose(); // finalizes the RIFF header
        var wav = _buffer.ToArray();
        var duration = TimeSpan.FromSeconds((double)_bytes / Format.AverageBytesPerSecond);
        Cleanup();
        return (wav, duration);
    }

    void Cleanup()
    {
        _waveIn?.Dispose();
        _waveIn = null;
        _writer?.Dispose();
        _writer = null;
        _buffer = null;
    }

    public void Dispose() => Cleanup();
}
