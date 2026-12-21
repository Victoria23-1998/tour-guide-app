using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Microsoft.Extensions.Options;

namespace TourGuide.Api.Audio;

// Converts WAV to MP3 with the LAME command-line encoder: WAV in through stdin, MP3 out through stdout,
// so nothing is written to disk.
public class LameMp3Encoder(IOptions<AudioOptions> options, ILogger<LameMp3Encoder> logger) : IAudioEncoder
{
    public const string Mp3 = "audio/mpeg";
    public const string Wav = "audio/wav";

    public async Task<EncodedAudio> EncodeAsync(byte[] wav, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(settings.EncodeTimeoutSeconds));
            var mp3 = await RunLameAsync(settings, wav, limit.Token);
            if (mp3.Length == 0)
            {
                throw new InvalidOperationException("LAME returned no audio.");
            }
            return new EncodedAudio(mp3, Mp3);
        }
        // Win32Exception: LAME is not installed. IOException: it stopped before reading all the input.
        // OperationCanceledException: our timeout, unless the caller cancelled.
        catch (Exception ex) when (ex is Win32Exception or IOException or InvalidOperationException
                                       or OperationCanceledException
                                   && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not convert story audio to MP3, so it is kept as WAV");
            return new EncodedAudio(wav, Wav);
        }
    }

    private static async Task<byte[]> RunLameAsync(AudioOptions settings, byte[] wav, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(settings.LamePath)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        // --quiet: no progress output. -m m: mono. -b: constant bitrate (kbps). "- -": read stdin, write stdout.
        string[] arguments =
            ["--quiet", "-m", "m", "-b", settings.Mp3Bitrate.ToString(CultureInfo.InvariantCulture), "-", "-"];
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new InvalidOperationException("LAME did not start.");
        // Read stdout and stderr while stdin is written: a full pipe would otherwise block both programs.
        using var output = new MemoryStream();
        var reading = process.StandardOutput.BaseStream.CopyToAsync(output, cancellationToken);
        var errors = process.StandardError.ReadToEndAsync(cancellationToken);
        try
        {
            await process.StandardInput.BaseStream.WriteAsync(wav, cancellationToken);
            process.StandardInput.Close();

            await reading;
            var errorText = await errors;
            await process.WaitForExitAsync(cancellationToken);
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException($"LAME exited with code {process.ExitCode}: {errorText.Trim()}");
            }
            return output.ToArray();
        }
        catch
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            // Let the readers finish (the pipes close with the process) before `output` is disposed, so nothing
            // keeps running in the background. Their own errors don't matter any more.
            try
            {
                await Task.WhenAll(reading, errors);
            }
            catch
            {
                // Ignored: the first error is the one rethrown below.
            }
            throw;
        }
    }
}
