using System.Diagnostics;
using DesktopAgent.Core.Interfaces;

namespace DesktopAgent.Speech;

public sealed class OfflineSpeechService : ISpeechService
{
    private readonly string _speechRoot;
    private Process? _synthProcess;

    public OfflineSpeechService(string speechRoot)
    {
        _speechRoot = speechRoot;
    }

    public bool RecognitionAvailable => File.Exists(WhisperPath) && File.Exists(WhisperModelPath);
    public bool SynthesisAvailable => File.Exists(PiperPath) && File.Exists(PiperModelPath);

    public async Task<string> RecognizePushToTalkAsync(TimeSpan maxDuration, CancellationToken cancellationToken)
    {
        if (!RecognitionAvailable)
        {
            throw new InvalidOperationException("Offline speech recognition is not installed. Place whisper.cpp and a Whisper Tiny model in the speech-models folder.");
        }

        Directory.CreateDirectory(_speechRoot);
        var wavPath = Path.Combine(_speechRoot, "ptt.wav");
        await RecordWavAsync(wavPath, maxDuration, cancellationToken).ConfigureAwait(false);

        var start = new ProcessStartInfo
        {
            FileName = WhisperPath,
            Arguments = $"-m \"{WhisperModelPath}\" -f \"{wavPath}\" -nt -np",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Failed to start whisper.cpp.");
        var output = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        TryDelete(wavPath);
        return output.Trim();
    }

    public async Task SpeakAsync(string text, CancellationToken cancellationToken)
    {
        if (!SynthesisAvailable)
        {
            throw new InvalidOperationException("Offline speech synthesis is not installed. Place Piper and a voice model in the speech-models folder.");
        }

        await InterruptSpeechAsync().ConfigureAwait(false);
        var wavPath = Path.Combine(_speechRoot, "tts.wav");
        var start = new ProcessStartInfo
        {
            FileName = PiperPath,
            Arguments = $"--model \"{PiperModelPath}\" --output_file \"{wavPath}\"",
            UseShellExecute = false,
            RedirectStandardInput = true,
            CreateNoWindow = true
        };
        _synthProcess = Process.Start(start) ?? throw new InvalidOperationException("Failed to start Piper.");
        await _synthProcess.StandardInput.WriteAsync(text.AsMemory(), cancellationToken).ConfigureAwait(false);
        _synthProcess.StandardInput.Close();
        await _synthProcess.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        PlayWav(wavPath);
    }

    public Task InterruptSpeechAsync()
    {
        try
        {
            if (_synthProcess is { HasExited: false })
            {
                _synthProcess.Kill(entireProcessTree: true);
            }
        }
        catch (Exception)
        {
            // Ignore cleanup races.
        }

        _synthProcess = null;
        return Task.CompletedTask;
    }

    private string WhisperPath => Path.Combine(_speechRoot, "whisper-cli.exe");
    private string WhisperModelPath => Path.Combine(_speechRoot, "ggml-tiny.bin");
    private string PiperPath => Path.Combine(_speechRoot, "piper.exe");
    private string PiperModelPath => Directory.Exists(_speechRoot)
        ? Directory.EnumerateFiles(_speechRoot, "*.onnx").FirstOrDefault() ?? Path.Combine(_speechRoot, "voice.onnx")
        : Path.Combine(_speechRoot, "voice.onnx");

    private static async Task RecordWavAsync(string wavPath, TimeSpan maxDuration, CancellationToken cancellationToken)
    {
        // Use Windows winmm MCI for a short push-to-talk capture without a permanent speech model.
        NativeMci.Send("open new type waveaudio alias odarec");
        NativeMci.Send("record odarec");
        try
        {
            await Task.Delay(maxDuration, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            NativeMci.Send("stop odarec");
            NativeMci.Send($"save odarec \"{wavPath}\"");
            NativeMci.Send("close odarec");
        }
    }

    private static void PlayWav(string wavPath)
    {
        if (File.Exists(wavPath))
        {
            NativeMci.Send($"play \"{wavPath}\"");
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception)
        {
            // Temporary audio cleanup is best-effort.
        }
    }

    private static class NativeMci
    {
        [System.Runtime.InteropServices.DllImport("winmm.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern int mciSendString(string command, string? returnValue, int returnLength, IntPtr callback);

        public static void Send(string command) => mciSendString(command, null, 0, IntPtr.Zero);
    }
}
