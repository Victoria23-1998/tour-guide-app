using System.Data.Common;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;

namespace TourGuide.Api.Places;

public interface IPlaceSaveQueue
{
    // Returns at once: the places are saved later, in the background.
    void Enqueue(IReadOnlyList<NearbyPlace> places);
}

// Saves nearby places in the background, so a slow or frozen database never delays /nearby.
// One batch at a time; the queue is bounded, so while the database is stuck, the oldest batches
// are dropped instead of using more and more memory. A later search saves those places again.
public sealed class PlaceSaveQueue(IServiceScopeFactory scopes, ILogger<PlaceSaveQueue> logger)
    : BackgroundService, IPlaceSaveQueue
{
    public const int Capacity = 100;

    private readonly Channel<IReadOnlyList<NearbyPlace>> channel =
        Channel.CreateBounded<IReadOnlyList<NearbyPlace>>(new BoundedChannelOptions(Capacity)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true,
        });

    public void Enqueue(IReadOnlyList<NearbyPlace> places)
    {
        if (places.Count > 0)
        {
            channel.Writer.TryWrite(places);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var places in channel.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                // A scope per batch: IPlaceStore uses the scoped DbContext.
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IPlaceStore>().SaveAsync(places, stoppingToken);
            }
            catch (Exception ex) when (ex is DbException or DbUpdateException)
            {
                // Don't log lat/lon or page ids: the user's position and path are personal data.
                logger.LogWarning(ex, "Could not save {Count} nearby places", places.Count);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // A bug, not the database. Log it loudly, but keep the loop alive for the next batch.
                logger.LogError(ex, "Saving nearby places failed");
            }
        }
    }
}
