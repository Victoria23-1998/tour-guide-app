namespace TourGuide.Api.Places;

public static class PlacesExtensions
{
    public static IServiceCollection AddPlaces(this IServiceCollection services)
    {
        services.AddScoped<IPlaceStore, PlaceStore>();

        // One instance is both the queue the endpoint writes to and the background service that empties it.
        services.AddSingleton<PlaceSaveQueue>();
        services.AddSingleton<IPlaceSaveQueue>(provider => provider.GetRequiredService<PlaceSaveQueue>());
        services.AddHostedService(provider => provider.GetRequiredService<PlaceSaveQueue>());

        return services;
    }
}
