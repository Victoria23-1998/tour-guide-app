using TourGuide.Api.Ai;
using TourGuide.Api.Places;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Tests;

// Stands in for Wikipedia in endpoint tests, so tests never call the real network.
public class FakeWikipediaClient : IWikipediaClient
{
    public List<NearbyPlace> Places { get; init; } = [];
    public Exception? Error { get; init; }
    public int? LastRadius { get; private set; }

    // Keyed by (language, title), like the real lookup.
    public Dictionary<(string Language, string Title), WikipediaArticle> Articles { get; init; } = [];
    public int ArticleCalls { get; private set; }

    public Task<IReadOnlyList<NearbyPlace>> GetNearbyAsync(
        double lat, double lon, int radiusMeters, CancellationToken cancellationToken = default)
    {
        LastRadius = radiusMeters;
        return Error is null
            ? Task.FromResult<IReadOnlyList<NearbyPlace>>(Places)
            : Task.FromException<IReadOnlyList<NearbyPlace>>(Error);
    }

    public Task<WikipediaArticle?> GetArticleAsync(
        string language, string title, CancellationToken cancellationToken = default)
    {
        ArticleCalls++;
        return Error is null
            ? Task.FromResult(Articles.GetValueOrDefault((language, title)))
            : Task.FromException<WikipediaArticle?>(Error);
    }
}

// Stands in for the AI, so tests never call Gemini or Claude (or use their quota).
public class FakeStoryWriter : IStoryWriter
{
    public Exception? Error { get; init; }
    public int Calls { get; private set; }
    public string? LastLanguage { get; private set; }

    public Task<WrittenStory> WriteAsync(
        WikipediaArticle article, string language, CancellationToken cancellationToken = default)
    {
        Calls++;
        LastLanguage = language;
        return Error is null
            ? Task.FromResult(new WrittenStory($"¡Bienvenido a {article.Title}! {article.Extract}", "fake-model"))
            : Task.FromException<WrittenStory>(Error);
    }
}
