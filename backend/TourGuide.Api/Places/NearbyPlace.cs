using System.Text.Json.Serialization;

namespace TourGuide.Api.Places;

// Language: the Wikipedia the title comes from ("es" when the place has a Spanish article, otherwise "en").
// Its story is read from the article with this title in that Wikipedia.
// TitleChecked: false when the preferred-language titles could not be looked up, so the title may be an
// English stand-in. PlaceStore then keeps the title it saved before. Not sent to the phone.
public record NearbyPlace(
    int PageId,
    string Title,
    double Lat,
    double Lon,
    double DistanceMeters,
    string Language = "en",
    [property: JsonIgnore] bool TitleChecked = true);
