using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Ai;

// Writes stories with the Gemini API (REST generateContent), which has a free tier.
// Logs never name the page: a page id with a log timestamp would show where a user was and when.
public class GeminiStoryWriter(
    HttpClient httpClient, IOptions<GeminiOptions> options, ILogger<GeminiStoryWriter> logger) : IStoryWriter
{
    public const string ApiUrl = "https://generativelanguage.googleapis.com/v1beta/models/";

    public async Task<WrittenStory> WriteAsync(
        WikipediaArticle article, string language, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            logger.LogWarning("No Gemini API key is set (Gemini:ApiKey), so stories use the Wikipedia text");
            throw new StoryWriterException("The story service is not configured.");
        }

        // A new message for each attempt: HttpClient can't send the same one twice.
        HttpRequestMessage NewRequest()
        {
            var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiUrl}{settings.Model}:generateContent")
            {
                Content = JsonContent.Create(new GenerateRequest(
                    SystemInstruction: new Content([new Part(StoryPrompt.System(language))]),
                    Contents: [new Content([new Part(StoryPrompt.Article(article))], Role: "user")],
                    // Room for the model's thinking too, which counts as output on some models. A story is ~250 tokens.
                    GenerationConfig: new GenerationConfig(MaxOutputTokens: 4096))),
            };
            // The key goes in a header, not in "?key=" like Google's examples, so it never appears in a logged URL.
            request.Headers.Add("x-goog-api-key", settings.ApiKey);
            return request;
        }

        GenerateResponse? body;
        try
        {
            using var response = await SendAsync(NewRequest, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                await LogFailureAsync(response, cancellationToken);
                throw new StoryWriterException(response.StatusCode == HttpStatusCode.TooManyRequests
                    ? "The story service is busy."
                    : "The story service failed.");
            }

            body = await response.Content.ReadFromJsonAsync<GenerateResponse>(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Could not reach the Gemini API");
            throw new StoryWriterException("The story service is not reachable.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The HttpClient timeout (GeminiOptions.TimeoutSeconds) is reported as a cancellation.
            logger.LogWarning(ex, "The Gemini API did not answer in time");
            throw new StoryWriterException("The story service timed out.", ex);
        }
        // NotSupportedException: the answer was not JSON (e.g. a proxy's page with an unsupported charset).
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            logger.LogError(ex, "Could not read the Gemini API response");
            throw new StoryWriterException("The story service failed.", ex);
        }

        if (body?.PromptFeedback?.BlockReason is { } blockReason)
        {
            logger.LogWarning("Gemini blocked a story request ({BlockReason})", blockReason);
            throw new StoryWriterException($"The story could not be written ({blockReason}).");
        }

        // Check why the model stopped before reading the text: MAX_TOKENS or SAFETY would give a cut story.
        var candidate = body?.Candidates?.FirstOrDefault();
        if (candidate?.FinishReason != "STOP")
        {
            logger.LogWarning("A story stopped with {FinishReason}", candidate?.FinishReason ?? "no answer");
            throw new StoryWriterException($"The story could not be written ({candidate?.FinishReason}).");
        }

        // Thought summaries are marked with "thought": they are not part of the story.
        var text = string.Concat(
            (candidate.Content?.Parts ?? []).Where(part => part.Thought != true).Select(part => part.Text)).Trim();
        if (text.Length == 0)
        {
            throw new StoryWriterException("The story service returned no text.");
        }

        return new WrittenStory(text, body!.ModelVersion ?? settings.Model);
    }

    // Gemini often answers 503 "high demand" for a moment, so a server error gets one more try after a short
    // pause. Not a 429: the free quota won't be back in a second, and another try would only use more of it.
    private async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> newRequest, CancellationToken cancellationToken)
    {
        using (var first = newRequest())
        {
            var response = await httpClient.SendAsync(first, cancellationToken);
            if ((int)response.StatusCode < 500)
            {
                return response;
            }

            logger.LogWarning("Gemini API answered {StatusCode}, trying once more", (int)response.StatusCode);
            response.Dispose();
        }

        await Task.Delay(RetryDelay, cancellationToken);
        using var second = newRequest();
        return await httpClient.SendAsync(second, cancellationToken);
    }

    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    // Google's error body says why ("API_KEY_INVALID", "RESOURCE_EXHAUSTED"…). It never contains the key.
    private async Task LogFailureAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string? status = null, message = null;
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(cancellationToken);
            (status, message) = (error?.Error?.Status, error?.Error?.Message);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Not JSON (e.g. a proxy's HTML page): the status code is enough.
        }

        var code = (int)response.StatusCode;
        if (response.StatusCode == HttpStatusCode.TooManyRequests || code >= 500)
        {
            // The free tier's per-minute or daily limit, or Google is overloaded: it will pass.
            logger.LogWarning("Gemini API answered {StatusCode} {Status}: {Message}", code, status, message);
        }
        else
        {
            // Usually a missing or wrong key, or a model id that doesn't exist: needs a fix.
            logger.LogError("Gemini API answered {StatusCode} {Status}: {Message}", code, status, message);
        }
    }

    // The REST JSON shapes (camelCase, the default for JsonContent and ReadFromJsonAsync).
    private record GenerateRequest(Content SystemInstruction, List<Content> Contents, GenerationConfig GenerationConfig);

    private record Content(
        List<Part>? Parts,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Role = null);

    private record Part(
        string? Text,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Thought = null);

    private record GenerationConfig(int MaxOutputTokens);

    private record GenerateResponse(List<Candidate>? Candidates, PromptFeedback? PromptFeedback, string? ModelVersion);

    private record Candidate(Content? Content, string? FinishReason);

    private record PromptFeedback(string? BlockReason);

    private record ErrorResponse(ErrorDetail? Error);

    private record ErrorDetail(int Code, string? Message, string? Status);
}
