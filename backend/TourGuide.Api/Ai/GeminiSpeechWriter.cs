using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Options;

namespace TourGuide.Api.Ai;

// Reads stories aloud with Gemini text-to-speech (Interactions API, free tier).
// Logs never name the page: a page id with a log timestamp would show where a user was and when.
public class GeminiSpeechWriter(
    HttpClient httpClient, IOptions<GeminiOptions> options, ILogger<GeminiSpeechWriter> logger) : ISpeechWriter
{
    // Gemini TTS audio: 16-bit signed little-endian PCM, 24 kHz, mono.
    public const int SampleRate = 24000;

    public string Voice => options.Value.Voice;

    public bool IsConfigured => !string.IsNullOrWhiteSpace(options.Value.ApiKey);

    public async Task<SpokenStory> SpeakAsync(string text, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            logger.LogWarning("No Gemini API key is set (Gemini:ApiKey), so stories use the phone's voice");
            throw new StoryWriterException("The audio service is not configured.");
        }

        // snake_case field names, as in Google's Interactions API docs. The style goes in speech_metadata,
        // not in the text: the text is read word for word.
        var body = new JsonObject
        {
            ["model"] = settings.SpeechModel,
            ["input"] = new JsonArray(new JsonObject
            {
                ["type"] = "user_input",
                ["content"] = new JsonArray(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = text,
                    ["annotations"] = new JsonArray(new JsonObject
                    {
                        ["type"] = "speech_metadata",
                        ["style"] = settings.SpeechStyle,
                    }),
                }),
            }),
            ["response_format"] = new JsonObject { ["type"] = "audio" },
            ["generation_config"] = new JsonObject
            {
                ["speech_config"] = new JsonArray(new JsonObject { ["voice"] = settings.Voice }),
            },
        };

        var audio = await GeminiApi.SendAsync(
            httpClient,
            () => GeminiApi.Post("interactions", JsonContent.Create(body), settings.ApiKey),
            ReadAudioAsync,
            logger,
            "audio",
            cancellationToken);

        if (audio is null || audio.Length == 0)
        {
            logger.LogWarning("The Gemini API returned no audio");
            throw new StoryWriterException("The audio service returned no audio.");
        }

        return new SpokenStory(AsWav(audio), settings.SpeechModel);
    }

    // The audio is base64 in an output item of type "audio" ({"type": "audio", "data": "..."}). It is found
    // by its type wherever it sits in the answer, so small changes in the answer's layout don't break it.
    private static async Task<byte[]?> ReadAudioAsync(HttpContent content, CancellationToken cancellationToken)
    {
        await using var stream = await content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        return FindAudio(json.RootElement) is { } data ? Convert.FromBase64String(data) : null;
    }

    private static string? FindAudio(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                if (element.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                    && type.GetString() == "audio"
                    && element.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.String)
                {
                    return data.GetString();
                }
                foreach (var property in element.EnumerateObject())
                {
                    if (FindAudio(property.Value) is { } found)
                    {
                        return found;
                    }
                }
                return null;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    if (FindAudio(item) is { } found)
                    {
                        return found;
                    }
                }
                return null;
            default:
                return null;
        }
    }

    // The docs say a complete WAV file comes back. Raw PCM (no "RIFF" header) gets one, so browsers can play it.
    public static byte[] AsWav(byte[] audio)
    {
        if (audio.Length >= 4 && Encoding.ASCII.GetString(audio, 0, 4) == "RIFF")
        {
            return audio;
        }

        const short channels = 1, bitsPerSample = 16;
        const int byteRate = SampleRate * channels * bitsPerSample / 8;
        var wav = new byte[44 + audio.Length];
        var span = wav.AsSpan();
        Encoding.ASCII.GetBytes("RIFF").CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], 36 + audio.Length);
        Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16); // size of the "fmt " chunk
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], channels);
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], byteRate);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], channels * bitsPerSample / 8); // block align
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], bitsPerSample);
        Encoding.ASCII.GetBytes("data").CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], audio.Length);
        audio.CopyTo(span[44..]);
        return wav;
    }
}
