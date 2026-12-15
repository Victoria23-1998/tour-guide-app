using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Options;
using TourGuide.Api.Places;

namespace TourGuide.Api.Wikipedia;

public class WikipediaClient(
    HttpClient httpClient, IOptions<WikipediaOptions> options, ILogger<WikipediaClient> logger) : IWikipediaClient
{
    private const int MaxResults = 20;

    public async Task<IReadOnlyList<NearbyPlace>> GetNearbyAsync(
        double lat, double lon, int radiusMeters, CancellationToken cancellationToken = default)
    {
        var search = options.Value.SearchLanguage;
        // InvariantCulture keeps "40.4168" from becoming "40,4168" on a Spanish-locale machine.
        var coord = string.Create(CultureInfo.InvariantCulture, $"{lat}|{lon}");
        var url = string.Create(
            CultureInfo.InvariantCulture,
            $"{WikipediaOptions.ApiUrl(search)}?action=query&list=geosearch&gscoord={Uri.EscapeDataString(coord)}&gsradius={radiusMeters}&gslimit={MaxResults}&format=json");

        var response = await httpClient.GetFromJsonAsync<GeoSearchResponse>(url, cancellationToken);

        if (response?.Error is { } error)
        {
            throw new HttpRequestException($"Wikipedia error '{error.Code}': {error.Info}");
        }

        var places = (response?.Query?.GeoSearch ?? [])
            .Select(item => new NearbyPlace(item.PageId, item.Title, item.Lat, item.Lon, item.Dist, search))
            .OrderBy(place => place.DistanceMeters)
            .ToList();

        var preferred = options.Value.PreferredLanguage;
        if (places.Count == 0 || preferred == search)
        {
            return places;
        }

        var titles = await GetPreferredTitlesAsync(places, preferred, cancellationToken);
        return places
            .Select(place => titles.TryGetValue(place.PageId, out var title)
                ? place with { Title = title, Language = preferred }
                : place)
            .ToList();
    }

    // Page id → title of the same article in the preferred-language Wikipedia (one request for all places).
    // The titles are a nice extra: if this request fails, the places keep their search-language titles.
    private async Task<Dictionary<int, string>> GetPreferredTitlesAsync(
        IReadOnlyList<NearbyPlace> places, string language, CancellationToken cancellationToken)
    {
        var pageIds = string.Join('|', places.Select(place => place.PageId.ToString(CultureInfo.InvariantCulture)));
        // lllimit counts links over all pages (default 10), so "max" is needed to get one for each of 20 pages.
        var url = $"{WikipediaOptions.ApiUrl(options.Value.SearchLanguage)}?action=query&prop=langlinks&lllang={language}&lllimit=max&pageids={Uri.EscapeDataString(pageIds)}&format=json&formatversion=2";

        try
        {
            var response = await httpClient.GetFromJsonAsync<LangLinksResponse>(url, cancellationToken);
            if (response?.Error is { } error)
            {
                throw new HttpRequestException($"Wikipedia error '{error.Code}': {error.Info}");
            }

            return (response?.Query?.Pages ?? [])
                .Select(page => (page.PageId, Link: page.LangLinks?.FirstOrDefault(link => link.Lang == language)))
                .Where(item => !string.IsNullOrWhiteSpace(item.Link?.Title))
                .DistinctBy(item => item.PageId)
                .ToDictionary(item => item.PageId, item => item.Link!.Title);
        }
        // TaskCanceledException is the HttpClient timeout, unless the caller cancelled the request.
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                   && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not get the {Language} titles of nearby places", language);
            return [];
        }
    }

    public async Task<WikipediaArticle?> GetArticleAsync(
        string language, string title, CancellationToken cancellationToken = default)
    {
        // exintro + explaintext: only the intro, as plain text (no HTML), which is enough for a short story.
        // redirects: a title that was renamed since we saved it still finds its article.
        var url = $"{WikipediaOptions.ApiUrl(language)}?action=query&prop=extracts%7Ccoordinates&exintro=1&explaintext=1&redirects=1&titles={Uri.EscapeDataString(title)}&format=json&formatversion=2";

        var response = await httpClient.GetFromJsonAsync<ArticleResponse>(url, cancellationToken);

        if (response?.Error is { } error)
        {
            throw new HttpRequestException($"Wikipedia error '{error.Code}': {error.Info}");
        }

        var page = response?.Query?.Pages.FirstOrDefault();
        if (page is null || page.Missing || string.IsNullOrWhiteSpace(page.Title)
            || string.IsNullOrWhiteSpace(page.Extract))
        {
            return null;
        }

        var coordinates = page.Coordinates?.FirstOrDefault();
        return new WikipediaArticle(language, page.Title, page.Extract.Trim(), coordinates?.Lat, coordinates?.Lon);
    }
}
