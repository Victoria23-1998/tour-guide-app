using System.Data.Common;
using System.Threading.Channels;
using Microsoft.EntityFrameworkCore;

namespace TourGuide.Api.Places;

public interface IPlaceSaveQueue
{
    // The returned task completes when the batch is saved, fails to save, or is dropped. It never faults:
    // saving is best effort, so the caller only uses it to wait (for a bounded time).
    Task Enqueue(IReadOnlyList<NearbyPlace> places);
}

// Saves nearby places in a BackgroundService, one batch at a time, each in its own DI scope.
// The endpoint waits for its batch only for a short time, so a frozen database never blocks /nearby,
// and a request never shares (or disposes) the DbContext of a save that is still running.
// The queue is bounded: while the database is stuck, the oldest batches are dropped instead of using
// more and more memory. A later search saves those places again.
public sealed class PlaceSaveQueue : BackgroundService, IPlaceSaveQueue
{
    public const int Capacity = 100;

    private readonly IServiceScopeFactory scopes;
    private readonly ILogger<PlaceSaveQueue> logger;
    private readonly Channel<Batch> channel;

    public PlaceSaveQueue(IServiceScopeFactory scopes, ILogger<PlaceSaveQueue> logger)
    {
        this.scopes = scopes;
        this.logger = logger;
        channel = Channel.CreateBounded<Batch>(
            new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true },
            dropped => dropped.Done.TrySetResult());
    }

    public Task Enqueue(IReadOnlyList<NearbyPlace> places)
    {
        if (places.Count == 0)
        {
            return Task.CompletedTask;
        }
        var batch = new Batch(places, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        if (!channel.Writer.TryWrite(batch))
        {
            batch.Done.TrySetResult();
        }
        return batch.Done.Task;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (var batch in channel.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                using var scope = scopes.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IPlaceStore>().SaveAsync(batch.Places, stoppingToken);
            }
            catch (Exception ex) when (ex is DbException or DbUpdateException)
            {
                // Don't log lat/lon or page ids: the user's position and path are personal data.
                logger.LogWarning(ex, "Could not save {Count} nearby places", batch.Places.Count);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                // A bug, not the database. Log it loudly, but keep the loop alive for the next batch.
                logger.LogError(ex, "Saving nearby places failed");
            }
            finally
            {
                batch.Done.TrySetResult();
            }
        }
    }

    private record Batch(IReadOnlyList<NearbyPlace> Places, TaskCompletionSource Done);
}
