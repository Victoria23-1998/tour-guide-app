using Microsoft.EntityFrameworkCore;
using TourGuide.Api.Data;

namespace TourGuide.Api.Places;

public class PlaceStore(TourGuideDbContext db) : IPlaceStore
{
    public async Task SaveAsync(IReadOnlyList<NearbyPlace> places, CancellationToken cancellationToken = default)
    {
        if (places.Count == 0)
        {
            return;
        }

        var ids = places.Select(place => place.PageId).ToList();
        var known = await db.Places
            .Where(place => ids.Contains(place.PageId))
            .ToDictionaryAsync(place => place.PageId, cancellationToken);

        // DistinctBy: one row per page, even if the list repeats a page.
        foreach (var nearby in places.DistinctBy(place => place.PageId))
        {
            if (!known.TryGetValue(nearby.PageId, out var place))
            {
                place = new Place { PageId = nearby.PageId, Title = nearby.Title };
                db.Places.Add(place);
            }

            // EF Core only writes the values that changed, so an unchanged place costs no UPDATE.
            place.Title = Truncate(nearby.Title, Place.TitleMaxLength);
            place.Lat = nearby.Lat;
            place.Lon = nearby.Lon;
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        // Don't cut an emoji (a UTF-16 surrogate pair) in half.
        var length = char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength;
        return value[..length];
    }
}
