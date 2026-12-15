namespace TourGuide.Api.Wikipedia;

// The intro of a Wikipedia article as plain text, used as the source for a story.
// Language: the Wikipedia it comes from, which is also the language of Title and Extract.
public record WikipediaArticle(string Language, string Title, string Extract, double? Lat, double? Lon);
