namespace TourGuide.Api.Places;

// Language: the Wikipedia the title comes from ("es" when the place has a Spanish article, otherwise "en").
// Its story is read from the article with this title in that Wikipedia.
public record NearbyPlace(
    int PageId, string Title, double Lat, double Lon, double DistanceMeters, string Language = "en");
