using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using TourGuide.Api.Places;

namespace TourGuide.Api.Tests;

public class PlaceSaveQueueTests
{
    private static readonly NearbyPlace Sol = new(1, "Puerta del Sol", 40.4169, -3.7035, 10);
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task SavesQueuedPlaces_InTheBackground()
    {
        var store = new RecordingPlaceStore();
        using var queue = await StartQueueAsync(store);

        await queue.Enqueue([Sol]).WaitAsync(Wait);

        Assert.Equal("Puerta del Sol", Assert.Single(Assert.Single(store.Saved)).Title);
    }

    [Theory]
    [InlineData(typeof(DbUpdateException))]
    [InlineData(typeof(InvalidOperationException))]
    public async Task KeepsSaving_AfterAFailedBatch_WhoseTaskStillCompletes(Type errorType)
    {
        var store = new RecordingPlaceStore { FailFirst = (Exception)Activator.CreateInstance(errorType, "boom")! };
        using var queue = await StartQueueAsync(store);

        var failed = queue.Enqueue([Sol]);
        await queue.Enqueue([Sol with { PageId = 2 }]).WaitAsync(Wait);

        Assert.True(failed.IsCompletedSuccessfully);
        Assert.Equal(2, Assert.Single(Assert.Single(store.Saved)).PageId);
    }

    [Fact]
    public async Task IgnoresEmptyBatches()
    {
        var store = new RecordingPlaceStore();
        using var queue = await StartQueueAsync(store);

        await queue.Enqueue([]).WaitAsync(Wait);
        await queue.Enqueue([Sol]).WaitAsync(Wait);

        Assert.Equal(1, store.Calls);
    }

    [Fact]
    public async Task DropsTheOldestBatch_WhenTheDatabaseIsStuck()
    {
        var store = new RecordingPlaceStore { Gate = new TaskCompletionSource() };
        using var queue = await StartQueueAsync(store);

        var first = queue.Enqueue([Sol]); // taken by the worker, which then waits at the gate
        await store.Started.Task.WaitAsync(Wait);
        var oldestWaiting = queue.Enqueue([Sol with { PageId = 2 }]);
        for (var i = 0; i < PlaceSaveQueue.Capacity; i++)
        {
            _ = queue.Enqueue([Sol with { PageId = 100 + i }]);
        }

        // The queue was full, so the oldest waiting batch was dropped, and its caller isn't left waiting.
        await oldestWaiting.WaitAsync(Wait);
        Assert.False(first.IsCompleted);
        store.Gate.SetResult();
        await first.WaitAsync(Wait);
    }

    private static async Task<PlaceSaveQueue> StartQueueAsync(IPlaceStore store)
    {
        var services = new ServiceCollection().AddSingleton(store).BuildServiceProvider();
        var queue = new PlaceSaveQueue(
            services.GetRequiredService<IServiceScopeFactory>(), NullLogger<PlaceSaveQueue>.Instance);
        await queue.StartAsync(CancellationToken.None);
        return queue;
    }

    // Thread-safe: the queue calls it from its background loop while the test reads it.
    private class RecordingPlaceStore : IPlaceStore
    {
        private int calls;

        public Exception? FailFirst { get; set; }
        public TaskCompletionSource? Gate { get; init; }
        public TaskCompletionSource Started { get; } = new();
        public ConcurrentQueue<IReadOnlyList<NearbyPlace>> Saved { get; } = new();
        public int Calls => Volatile.Read(ref calls);

        public async Task SaveAsync(IReadOnlyList<NearbyPlace> places, CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref calls);
            Started.TrySetResult();
            if (Gate is not null)
            {
                await Gate.Task;
            }
            if (Interlocked.Exchange(ref failFirstTaken, 1) == 0 && FailFirst is { } error)
            {
                throw error;
            }
            Saved.Enqueue(places);
        }

        private int failFirstTaken;
    }
}
