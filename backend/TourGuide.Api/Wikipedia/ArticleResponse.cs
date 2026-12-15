using System.Text.Json.Serialization;

namespace TourGuide.Api.Wikipedia;

// Shape of api.php?action=query&prop=extracts|coordinates&pageids=...&format=json&formatversion=2
public record ArticleResponse(
    [property: JsonPropertyName("query")] ArticleQuery? Query,
    [property: JsonPropertyName("error")] WikipediaError? Error);

public record ArticleQuery(
    [property: JsonPropertyName("pages")] List<ArticlePage> Pages);

public record ArticlePage(
    [property: JsonPropertyName("pageid")] int PageId,
    [property: JsonPropertyName("title")] string? Title,
    [property: JsonPropertyName("missing")] bool Missing,
    [property: JsonPropertyName("extract")] string? Extract,
    [property: JsonPropertyName("coordinates")] List<ArticleCoordinates>? Coordinates);

public record ArticleCoordinates(
    [property: JsonPropertyName("lat")] double Lat,
    [property: JsonPropertyName("lon")] double Lon);
