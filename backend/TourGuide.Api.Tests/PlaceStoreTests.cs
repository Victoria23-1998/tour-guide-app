using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using TourGuide.Api.Data;
using TourGuide.Api.Places;

namespace TourGuide.Api.Tests;

public sealed class PlaceStoreTests : IDisposable
{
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
        await SaveAsync(new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10));

        using var db = new TourGuideDbContext(options);
        var place = Assert.Single(db.Places);
        Assert.Equal("Puerta del Sol", place.Title);
        Assert.Equal(40.4169, place.Lat);
    }

    [Fact]
    public async Task SaveAsync_UpdatesKnownPlaces_WithoutDuplicates()
    {
        await SaveAsync(new NearbyPlace(1, "Old title", 40.0, -3.0, 10));
        await SaveAsync(
            new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10),
            new NearbyPlace(2, "Plaza Mayor", 40.4155, -3.7074, 360));

        using var db = new TourGuideDbContext(options);
        var places = db.Places.OrderBy(p => p.PageId).ToList();
        Assert.Equal(2, places.Count);
        Assert.Equal("Puerta del Sol", places[0].Title);
        Assert.Equal(-3.7035, places[0].Lon);
    }

    [Fact]
    public async Task SaveAsync_SavesTheLanguageOfTheTitle_AndUpdatesIt()
    {
        // Saved with its English title first, then /nearby finds the Spanish article.
        await SaveAsync(new NearbyPlace(1, "Sol (Madrid)", 40.4169, -3.7035, 10, "en"));
        await SaveAsync(new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10, "es"));

        using var db = new TourGuideDbContext(options);
        var place = Assert.Single(db.Places);
        Assert.Equal(("Puerta del Sol", "es"), (place.Title, place.Language));
    }

    [Fact]
    public async Task SaveAsync_KeepsTheSavedTitle_WhenTheTitleWasNotChecked()
    {
        // The Spanish title lookup failed this time: the English stand-in must not replace the Spanish title.
        await SaveAsync(new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10, "es"));
        await SaveAsync(
            new NearbyPlace(1, "Sol (Madrid)", 40.4170, -3.7035, 10, "en", TitleChecked: false),
            new NearbyPlace(2, "Plaza Mayor", 40.4155, -3.7074, 360, "en", TitleChecked: false));

        using var db = new TourGuideDbContext(options);
        var places = db.Places.OrderBy(p => p.PageId).ToList();
        Assert.Equal(("Puerta del Sol", "es", 40.4170), (places[0].Title, places[0].Language, places[0].Lat));
        // A new place is saved with the title it has.
        Assert.Equal(("Plaza Mayor", "en"), (places[1].Title, places[1].Language));
    }

    [Fact]
    public async Task SaveAsync_KeepsOneRow_WhenAPageIsRepeated()
    {
        await SaveAsync(
            new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10),
            new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10));

        using var db = new TourGuideDbContext(options);
        Assert.Single(db.Places);
    }

    [Fact]
    public async Task SaveAsync_TruncatesLongTitles()
    {
        await SaveAsync(new NearbyPlace(1, new string('a', 300), 0, 0, 0));

        using var db = new TourGuideDbContext(options);
        Assert.Equal(Place.TitleMaxLength, db.Places.Single().Title.Length);
    }

    [Fact]
    public async Task SaveAsync_DoesNotCutAnEmojiInHalf()
    {
        // The emoji (two UTF-16 chars) sits on the cut: chars 254 and 255.
        var title = new string('a', Place.TitleMaxLength - 1) + "🏛" + "more text";

        await SaveAsync(new NearbyPlace(1, title, 0, 0, 0));

        using var db = new TourGuideDbContext(options);
        Assert.Equal(new string('a', Place.TitleMaxLength - 1), db.Places.Single().Title);
    }

    [Fact]
    public async Task Database_RejectsASecondStory_ForTheSamePlaceAndLanguage()
    {
        await SaveAsync(new NearbyPlace(1, "Puerta del Sol", 40.4169, -3.7035, 10));
        using var db = new TourGuideDbContext(options);
        db.Stories.Add(new Story { PageId = 1, Language = "en", Text = "First", Model = "test" });
        db.Stories.Add(new Story { PageId = 1, Language = "en", Text = "Second", Model = "test" });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    private async Task SaveAsync(params NearbyPlace[] places)
    {
        using var db = new TourGuideDbContext(options);
        await new PlaceStore(db).SaveAsync(places);
    }
}
