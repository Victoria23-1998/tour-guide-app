using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TourGuide.Api.Places;

namespace TourGuide.Api.Tests;

public class PlaceSaveQueueTests
{
    private static readonly NearbyPlace Sol = new(1, "Puerta del Sol", 40.4169, -3.7035, 10);

    [Fact]
    public async Task SavesQueuedPlaces_InTheBackground()
    {
        var store = new RecordingPlaceStore();
        using var queue = await StartQueueAsync(store);

        queue.Enqueue([Sol]);

        await WaitUntilAsync(() => store.Saved.Count == 1);
        Assert.Equal("Puerta del Sol", Assert.Single(store.Saved[0]).Title);
    }

    [Theory]
    [InlineData(typeof(DbUpdateException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task KeepsSaving_AfterAFailedBatch(Type errorType)
    {
        var store = new RecordingPlaceStore { FailFirst = (Exception)Activator.CreateInstance(errorType, "boom")! };
        using var queue = await StartQueueAsync(store);

        queue.Enqueue([Sol]);
        queue.Enqueue([Sol with { PageId = 2 }]);

        await WaitUntilAsync(() => store.Saved.Count == 1);
        Assert.Equal(2, Assert.Single(store.Saved[0]).PageId);
    }

    [Fact]
    public async Task IgnoresEmptyBatches()
    {
        var store = new RecordingPlaceStore();
        using var queue = await StartQueueAsync(store);

        queue.Enqueue([]);
        queue.Enqueue([Sol]);

        await WaitUntilAsync(() => store.Saved.Count == 1);
        Assert.Equal(1, store.Calls);
    }

    private static async Task<PlaceSaveQueue> StartQueueAsync(IPlaceStore store)
    {
        var services = new ServiceCollection().AddSingleton(store).BuildServiceProvider();
        var queue = new PlaceSaveQueue(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<PlaceSaveQueue>.Instance);
        await queue.StartAsync(CancellationToken.None);
        return queue;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 100 && !condition(); i++)
        {
            await Task.Delay(20);
        }
        Assert.True(condition(), "The background save didn't happen in time.");
    }

    private class RecordingPlaceStore : IPlaceStore
    {
        public Exception? FailFirst { get; set; }
        public List<IReadOnlyList<NearbyPlace>> Saved { get; } = [];
        public int Calls { get; private set; }

        public Task SaveAsync(IReadOnlyList<NearbyPlace> places, CancellationToken cancellationToken = default)
        {
            Calls++;
            if (FailFirst is { } error)
            {
                FailFirst = null;
                return Task.FromException(error);
            }
            lock (Saved)
            {
                Saved.Add(places);
            }
            return Task.CompletedTask;
        }
    }
}
