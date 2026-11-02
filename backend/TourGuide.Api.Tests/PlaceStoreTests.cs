using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TourGuide.Api.Data;
using TourGuide.Api.Places;

namespace TourGuide.Api.Tests;

public sealed class PlaceStoreTests : IDisposable
{
    private static readonly DateTime Now = new(2026, 11, 2, 10, 0, 0, DateTimeKind.Utc);

    private readonly SqliteConnection connection = new("DataSource=:memory:");
    private readonly DbContextOptions<TourGuideDbContext> options;

    public PlaceStoreTests()
    {
        connection.Open();
        options = new DbContextOptionsBuilder<TourGuideDbContext>().UseSqlite(connection).Options;
        using var db = new TourGuideDbContext(options);
        db.Database.EnsureCreated();
    }

    public void Dispose() => connection.Dispose();

    [Fact]
    public async Task SaveAsync_InsertsNewPlaces()
    {
        await SaveAsync(Now, new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10));

        using var db = new TourGuideDbContext(options);
        var place = Assert.Single(db.Places);
        Assert.Equal("Puerta del Sol", place.Title);
        Assert.Equal(40.4169, place.Lat);
        Assert.Equal(Now, place.UpdatedAt);
    }

    [Fact]
    public async Task SaveAsync_UpdatesKnownPlaces_WithoutDuplicates()
    {
        await SaveAsync(Now, new NearbyPlace(1, "Old title", 40.0, -3.0, 10));
        await SaveAsync(
            Now.AddDays(1),
            new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10),
            new NearbyPlace(2, "Plaza Mayor", 40.4155, -3.7074, 360));

        using var db = new TourGuideDbContext(options);
        var places = db.Places.OrderBy(p => p.PageId).ToList();
        Assert.Equal(2, places.Count);
        Assert.Equal("Puerta del Sol", places[0].Title);
        Assert.Equal(-3.7035, places[0].Lon);
        Assert.Equal(Now.AddDays(1), places[0].UpdatedAt);
    }

    [Fact]
    public async Task SaveAsync_KeepsOneRow_WhenAPageIsRepeated()
    {
        await SaveAsync(
            Now,
            new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10),
            new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10));

        using var db = new TourGuideDbContext(options);
        Assert.Single(db.Places);
    }

    [Fact]
    public async Task SaveAsync_TruncatesLongTitles()
    {
        await SaveAsync(Now, new NearbyPlace(1, new string('a', 300), 0, 0, 0));

        using var db = new TourGuideDbContext(options);
        Assert.Equal(Place.TitleMaxLength, db.Places.Single().Title.Length);
    }

    [Fact]
    public async Task Database_RejectsASecondStory_ForTheSamePlaceAndLanguage()
    {
        await SaveAsync(Now, new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10));
        using var db = new TourGuideDbContext(options);
        db.Stories.Add(new Story { PageId = 1, Language = "en", Text = "First", Model = "test", CreatedAt = Now });
        db.Stories.Add(new Story { PageId = 1, Language = "en", Text = "Second", Model = "test", CreatedAt = Now });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private async Task SaveAsync(DateTime now, params NearbyPlace[] places)
    {
        using var db = new TourGuideDbContext(options);
        await new PlaceStore(db, new FixedTimeProvider(now)).SaveAsync(places);
    }

    private class FixedTimeProvider(DateTime utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(utcNow);
    }
}
