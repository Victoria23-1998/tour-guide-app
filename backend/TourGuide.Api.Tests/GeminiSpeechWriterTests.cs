using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TourGuide.Api.Ai;

namespace TourGuide.Api.Tests;

// A fake HttpMessageHandler stands in for Google: tests never call the real Gemini API.
public class GeminiSpeechWriterTests
{
    private static readonly byte[] Wav = GeminiSpeechWriter.AsWav([1, 0, 2, 0]);

    // The audio sits in an output item of type "audio".
    private static string AudioJson(byte[] audio) => $$"""
        {
          "id": "interaction-1",
          "status": "completed",
          "steps": [ { "type": "model_output", "content": [
            { "type": "audio", "mime_type": "audio/wav", "data": "{{Convert.ToBase64String(audio)}}" }
          ] } ]
        }
        """;

    [Fact]
    public async Task SpeakAsync_SendsTheTextVoiceAndStyle_AndReturnsTheWav()
    {
        var writer = CreateWriter(HttpStatusCode.OK, AudioJson(Wav), out var handler);

        var spoken = await writer.SpeakAsync("La Puerta del Sol es una plaza.");

        Assert.Equal(Wav, spoken.Wav);
        Assert.Equal("gemini-3.8-flash-tts", spoken.Model);
        Assert.Equal("Charon", writer.Voice);

        var request = handler.Request!;
        Assert.Equal("https://generativelanguage.googleapis.com/v1beta/interactions", request.RequestUri!.AbsoluteUri);
        Assert.Equal("test-key", request.Headers.GetValues("x-goog-api-key").Single());

        using var body = JsonDocument.Parse(handler.Body!);
        var root = body.RootElement;
        Assert.Equal("gemini-3.8-flash-tts", root.GetProperty("model").GetString());
        var text = root.GetProperty("input")[0].GetProperty("content")[0];
        Assert.Equal("La Puerta del Sol es una plaza.", text.GetProperty("text").GetString());
        // The style is apart from the text, so it is never read aloud.
        Assert.Contains("calm", text.GetProperty("annotations")[0].GetProperty("style").GetString());
        Assert.Equal("audio", root.GetProperty("response_format").GetProperty("type").GetString());
        Assert.Equal("Charon",
            root.GetProperty("generation_config").GetProperty("speech_config")[0].GetProperty("voice").GetString());
    }

    [Fact]
    public async Task SpeakAsync_AddsAWavHeader_ToRawPcm()
    {
        var writer = CreateWriter(HttpStatusCode.OK, AudioJson([1, 0, 2, 0]), out _);

        var spoken = await writer.SpeakAsync("Hola.");

        Assert.Equal("RIFF", Encoding.ASCII.GetString(spoken.Wav, 0, 4));
        Assert.Equal(44 + 4, spoken.Wav.Length);
        Assert.Equal(GeminiSpeechWriter.SampleRate, BitConverter.ToInt32(spoken.Wav, 24));
    }

    [Fact]
    public async Task SpeakAsync_WithoutAKey_FailsWithoutCallingGoogle()
    {
        var writer = CreateWriter(HttpStatusCode.OK, AudioJson(Wav), out var handler, apiKey: null);

        await Assert.ThrowsAsync<StoryWriterException>(() => writer.SpeakAsync("Hola."));
        Assert.Null(handler.Request);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, """{ "error": { "code": 429, "message": "Quota exceeded.", "status": "RESOURCE_EXHAUSTED" } }""")]
    [InlineData(HttpStatusCode.OK, """{ "steps": [ { "type": "model_output", "content": [ { "type": "text", "text": "no audio" } ] } ] }""")]
    [InlineData(HttpStatusCode.OK, """{ "steps": [ { "content": [ { "type": "audio", "data": "not base64!" } ] } ] }""")]
    [InlineData(HttpStatusCode.OK, "not json")]
    public async Task SpeakAsync_Fails_WhenThereIsNoAudio(HttpStatusCode status, string json)
    {
        var writer = CreateWriter(status, json, out _);

        await Assert.ThrowsAsync<StoryWriterException>(() => writer.SpeakAsync("Hola."));
    }

    private static GeminiSpeechWriter CreateWriter(
        HttpStatusCode status, string json, out StubHandler handler, string? apiKey = "test-key")
    {
        handler = new StubHandler(() => new HttpResponseMessage(status)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        });
        return new GeminiSpeechWriter(
            new HttpClient(handler), Options.Create(new GeminiOptions { ApiKey = apiKey }),
            NullLogger<GeminiSpeechWriter>.Instance);
    }

    private class StubHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond();
        }
    }
}
