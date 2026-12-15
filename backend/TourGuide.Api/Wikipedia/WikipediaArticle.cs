namespace TourGuide.Api.Wikipedia;

// The intro of a Wikipedia article as plain text, used as the source for a story.
public record WikipediaArticle(int PageId, string Title, string Extract, double? Lat, double? Lon);
