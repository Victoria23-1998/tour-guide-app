using System.Text.Json.Serialization;

namespace TourGuide.Api.Wikipedia;

// Shape of api.php?action=query&prop=langlinks&lllang=es&pageids=...&format=json&formatversion=2
public record LangLinksResponse(
    [property: JsonPropertyName("query")] LangLinksQuery? Query,
    [property: JsonPropertyName("error")] WikipediaError? Error);

public record LangLinksQuery(
    [property: JsonPropertyName("pages")] List<LangLinksPage> Pages);

public record LangLinksPage(
    [property: JsonPropertyName("pageid")] int PageId,
    [property: JsonPropertyName("langlinks")] List<LangLink>? LangLinks);

public record LangLink(
    [property: JsonPropertyName("lang")] string Lang,
    [property: JsonPropertyName("title")] string Title);
