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

    public Dictionary<int, WikipediaArticle> Articles { get; init; } = [];
    public int ArticleCalls { get; private set; }

    public Task<IReadOnlyList<NearbyPlace>> GetNearbyAsync(
        double lat, double lon, int radiusMeters, CancellationToken cancellationToken = default)
    {
        LastRadius = radiusMeters;
        return Error is null
            ? Task.FromResult<IReadOnlyList<NearbyPlace>>(Places)
            : Task.FromException<IReadOnlyList<NearbyPlace>>(Error);
    }

    public Task<WikipediaArticle?> GetArticleAsync(int pageId, CancellationToken cancellationToken = default)
    {
        ArticleCalls++;
        return Error is null
            ? Task.FromResult(Articles.GetValueOrDefault(pageId))
            : Task.FromException<WikipediaArticle?>(Error);
    }
}

// Stands in for Claude, so tests never call the real AI (or pay for it).
public class FakeStoryWriter : IStoryWriter
{
    public Exception? Error { get; init; }
    public int Calls { get; private set; }

    public Task<WrittenStory> WriteAsync(WikipediaArticle article, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Error is null
            ? Task.FromResult(new WrittenStory($"Welcome to {article.Title}! {article.Extract}", "fake-model"))
            : Task.FromException<WrittenStory>(Error);
    }
}
