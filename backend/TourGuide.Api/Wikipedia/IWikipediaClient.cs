using TourGuide.Api.Places;

namespace TourGuide.Api.Wikipedia;

public interface IWikipediaClient
{
    // Searches WikipediaOptions.SearchLanguage, and uses the PreferredLanguage title when the article exists there.
    Task<IReadOnlyList<NearbyPlace>> GetNearbyAsync(
        double lat, double lon, int radiusMeters, CancellationToken cancellationToken = default);

    // The article with this title in the Wikipedia of `language`.
    // Returns null when the page does not exist or has no text.
    Task<WikipediaArticle?> GetArticleAsync(string language, string title, CancellationToken cancellationToken = default);
}
