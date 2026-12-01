namespace TourGuide.Api.Places;

public interface IPlaceStore
{
    // Inserts new places and updates the title and position of known ones.
    Task SaveAsync(IReadOnlyList<NearbyPlace> places, CancellationToken cancellationToken = default);
}
