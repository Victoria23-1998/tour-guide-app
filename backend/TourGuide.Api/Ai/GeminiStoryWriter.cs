using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Ai;

// Writes stories with the Gemini API (REST generateContent), which has a free tier.
// Logs never name the page: a page id with a log timestamp would show where a user was and when.
public class GeminiStoryWriter(
    HttpClient httpClient, IOptions<GeminiOptions> options, ILogger<GeminiStoryWriter> logger) : IStoryWriter
{
    public async Task<WrittenStory> WriteAsync(
        WikipediaArticle article, string language, CancellationToken cancellationToken = default)
    {
        var settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.ApiKey))
        {
            logger.LogWarning("No Gemini API key is set (Gemini:ApiKey), so stories use the Wikipedia text");
            throw new StoryWriterException("The story service is not configured.");
        }

        HttpRequestMessage NewRequest() => GeminiApi.Post(
            $"models/{settings.Model}:generateContent",
            JsonContent.Create(new GenerateRequest(
                SystemInstruction: new Content([new Part(StoryPrompt.System(language))]),
                Contents: [new Content([new Part(StoryPrompt.Article(article))], Role: "user")],
                // Room for the model's thinking too, which counts as output on some models. A story is ~250 tokens.
                GenerationConfig: new GenerationConfig(MaxOutputTokens: 4096))),
            settings.ApiKey);

        var body = await GeminiApi.SendAsync(
            httpClient,
            NewRequest,
            (content, token) => content.ReadFromJsonAsync<GenerateResponse>(token),
            logger,
            "story",
            cancellationToken);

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
}
