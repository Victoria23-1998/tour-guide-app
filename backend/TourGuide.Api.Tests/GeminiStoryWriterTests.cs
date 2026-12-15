using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using TourGuide.Api.Ai;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Tests;

// A fake HttpMessageHandler stands in for Google: tests never call the real Gemini API.
public class GeminiStoryWriterTests
{
    private static readonly WikipediaArticle Article =
        new("en", "Tower of London", "The Tower of London is a historic castle.", null, null);

    private const string StoryJson = """
        {
          "candidates": [ {
            "content": { "role": "model", "parts": [
              { "text": "Thinking about the castle…", "thought": true },
              { "text": "  Estás frente a la Torre de Londres.  " }
            ] },
            "finishReason": "STOP"
          } ],
          "modelVersion": "gemini-3.5-flash-lite-001"
        }
        """;

    [Fact]
    public async Task WriteAsync_SendsThePromptAndKey_AndReturnsTheStory()
    {
        var writer = CreateWriter(HttpStatusCode.OK, StoryJson, out var handler);

        var story = await writer.WriteAsync(Article, "es");

        Assert.Equal("Estás frente a la Torre de Londres.", story.Text);
        Assert.Equal("gemini-3.5-flash-lite-001", story.Model);

        var request = handler.Request!;
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(
            "https://generativelanguage.googleapis.com/v1beta/models/gemini-3.5-flash-lite:generateContent",
            request.RequestUri!.AbsoluteUri);
        // In a header, never in the URL.
        Assert.Equal("test-key", request.Headers.GetValues("x-goog-api-key").Single());
        Assert.DoesNotContain("test-key", request.RequestUri.AbsoluteUri);

        using var body = JsonDocument.Parse(handler.Body!);
        var system = body.RootElement.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString();
        Assert.Contains("Retell it in Spanish", system);
        Assert.Contains("no exclamation marks", system);
        var content = body.RootElement.GetProperty("contents")[0];
        Assert.Equal("user", content.GetProperty("role").GetString());
        var article = content.GetProperty("parts")[0].GetProperty("text").GetString();
        Assert.StartsWith("<article lang=\"en\" title=\"Tower of London\">", article);
        Assert.Contains("historic castle", article);
    }

    [Fact]
    public async Task WriteAsync_WithoutAKey_FailsWithoutCallingGoogle()
    {
        var writer = CreateWriter(HttpStatusCode.OK, StoryJson, out var handler, apiKey: null);

        await Assert.ThrowsAsync<StoryWriterException>(() => writer.WriteAsync(Article, "es"));
        Assert.Null(handler.Request);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, """{ "error": { "code": 400, "message": "API key not valid.", "status": "INVALID_ARGUMENT" } }""")]
    [InlineData(HttpStatusCode.TooManyRequests, """{ "error": { "code": 429, "message": "Quota exceeded.", "status": "RESOURCE_EXHAUSTED" } }""")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "<html>overloaded</html>")]
    public async Task WriteAsync_Fails_WhenGoogleAnswersWithAnError(HttpStatusCode status, string body)
    {
        var writer = CreateWriter(status, body, out _);

        await Assert.ThrowsAsync<StoryWriterException>(() => writer.WriteAsync(Article, "es"));
    }

    [Fact]
    public async Task WriteAsync_TriesOnceMore_WhenGoogleIsBusy()
    {
        var answers = new Queue<HttpStatusCode>([HttpStatusCode.ServiceUnavailable, HttpStatusCode.OK]);
        var handler = new StubHandler(_ => Json(answers.Dequeue(), StoryJson));
        var writer = new GeminiStoryWriter(new HttpClient(handler), Options("test-key"), NullLogger<GeminiStoryWriter>.Instance);

        var story = await writer.WriteAsync(Article, "es");

        Assert.Equal("Estás frente a la Torre de Londres.", story.Text);
        Assert.Equal(2, handler.Calls);
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, 2)]
    [InlineData(HttpStatusCode.TooManyRequests, 1)] // The quota won't be back in a second.
    [InlineData(HttpStatusCode.BadRequest, 1)]
    public async Task WriteAsync_TriesAtMostTwice_AndOnlyForServerErrors(HttpStatusCode status, int calls)
    {
        var writer = CreateWriter(status, "{}", out var handler);

        await Assert.ThrowsAsync<StoryWriterException>(() => writer.WriteAsync(Article, "es"));
        Assert.Equal(calls, handler.Calls);
    }

    [Theory]
    [InlineData("""{ "candidates": [ { "content": { "parts": [ { "text": "Estás frente a" } ] }, "finishReason": "MAX_TOKENS" } ] }""")]
    [InlineData("""{ "candidates": [ { "finishReason": "SAFETY" } ] }""")]
    [InlineData("""{ "promptFeedback": { "blockReason": "PROHIBITED_CONTENT" } }""")]
    [InlineData("""{ "candidates": [ { "content": { "parts": [ { "text": "  " } ] }, "finishReason": "STOP" } ] }""")]
    [InlineData("not json")]
    public async Task WriteAsync_Fails_WhenThereIsNoCompleteStory(string json)
    {
        var writer = CreateWriter(HttpStatusCode.OK, json, out _);

        await Assert.ThrowsAsync<StoryWriterException>(() => writer.WriteAsync(Article, "es"));
    }

    [Fact]
    public async Task WriteAsync_Fails_WhenGoogleIsNotReachable()
    {
        var handler = new StubHandler(_ => throw new HttpRequestException("no network"));
        var writer = new GeminiStoryWriter(new HttpClient(handler), Options("test-key"), NullLogger<GeminiStoryWriter>.Instance);

        await Assert.ThrowsAsync<StoryWriterException>(() => writer.WriteAsync(Article, "es"));
    }

    [Fact]
    public async Task WriteAsync_Fails_WhenGoogleIsTooSlow()
    {
        var handler = new StubHandler(_ => throw new TaskCanceledException("HttpClient.Timeout"));
        var writer = new GeminiStoryWriter(new HttpClient(handler), Options("test-key"), NullLogger<GeminiStoryWriter>.Instance);

        await Assert.ThrowsAsync<StoryWriterException>(() => writer.WriteAsync(Article, "es"));
    }

    private static IOptions<GeminiOptions> Options(string? apiKey) =>
        Microsoft.Extensions.Options.Options.Create(new GeminiOptions { ApiKey = apiKey });

    private static GeminiStoryWriter CreateWriter(
        HttpStatusCode status, string json, out StubHandler handler, string? apiKey = "test-key")
    {
        handler = new StubHandler(_ => Json(status, json));
        return new GeminiStoryWriter(new HttpClient(handler), Options(apiKey), NullLogger<GeminiStoryWriter>.Instance);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) => new(status)
    {
        Content = new StringContent(json, Encoding.UTF8, "application/json"),
    };

    private class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public HttpRequestMessage? Request { get; private set; }
        public string? Body { get; private set; }
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            Request = request;
            Body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            return respond(request);
        }
    }
}
