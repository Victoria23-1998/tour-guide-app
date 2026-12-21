using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TourGuide.Api.Audio;

namespace TourGuide.Api.Tests;

// The real LAME isn't installed where tests run, so small shell scripts stand in for it.
// They run the real process code: arguments, stdin, stdout, exit codes and the timeout.
public sealed class LameMp3EncoderTests : IDisposable
{
    private static readonly byte[] Wav = "RIFF....WAVEfmt fake wav"u8.ToArray();
    private readonly string folder = Directory.CreateTempSubdirectory("lame-tests").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task EncodeAsync_SendsTheWavThroughLame_AndReturnsMp3()
    {
        if (!OperatingSystem.IsLinux())
        {
            return; // The scripts are shell scripts; tests run in a Linux container (see CLAUDE.md).
        }
        // Writes its arguments to a file, then answers "MP3:" + what it reads.
        var lame = Script("echo \"$@\" > \"$(dirname \"$0\")/args\"; printf 'MP3:'; cat");

        var audio = await Encoder(lame).EncodeAsync(Wav);

        Assert.Equal("audio/mpeg", audio.ContentType);
        Assert.Equal([.. "MP3:"u8, .. Wav], audio.Data);
        Assert.Equal("--quiet -m m -b 48 - -", File.ReadAllText(Path.Combine(folder, "args")).Trim());
    }

    [Fact]
    public async Task EncodeAsync_KeepsTheWav_WhenLameIsMissing()
    {
        var audio = await Encoder(Path.Combine(folder, "no-such-lame")).EncodeAsync(Wav);

        Assert.Equal(("audio/wav", Wav), (audio.ContentType, audio.Data));
    }

    [Theory]
    [InlineData("cat > /dev/null; echo 'Unsupported audio format' >&2; exit 1")] // fails
    [InlineData("cat > /dev/null")] // succeeds without output
    [InlineData("sleep 30")] // hangs: stopped by the timeout
    public async Task EncodeAsync_KeepsTheWav_WhenLameFails(string body)
    {
        if (!OperatingSystem.IsLinux())
        {
            return;
        }

        var started = DateTime.UtcNow;
        var audio = await Encoder(Script(body), timeoutSeconds: 5).EncodeAsync(Wav);

        Assert.Equal(("audio/wav", Wav), (audio.ContentType, audio.Data));
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.Zero, TimeSpan.FromSeconds(15));
    }

    private string Script(string body)
    {
        var path = Path.Combine(folder, "lame");
        File.WriteAllText(path, $"#!/bin/sh\n{body}\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static LameMp3Encoder Encoder(string lamePath, int timeoutSeconds = 30) =>
        new(Options.Create(new AudioOptions { LamePath = lamePath, EncodeTimeoutSeconds = timeoutSeconds }),
            NullLogger<LameMp3Encoder>.Instance);
}
