using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TourGuide.Api.Ai;
using TourGuide.Api.Data;
using TourGuide.Api.Stories;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Tests;

// The database is shared by the tests in this class, so each test uses its own page ids.
// The preferred language is "es" (appsettings.json), so stories are written and cached in Spanish.
public class StoryEndpointsTests(TourGuideApiFactory factory) : IClassFixture<TourGuideApiFactory>
{
    private const string SpanishText = "La Puerta del Sol es una plaza de Madrid.";
    private const string EnglishText = "The Tower of London is a historic castle.";

    private static FakeWikipediaClient SpanishArticle(string title = "Puerta del Sol") => new()
    {
        Articles = { [("es", title)] = new WikipediaArticle("es", title, SpanishText, 40.4169, -3.7035) },
    };

    // A place the app has shown: /nearby saved it, with its title in the language of its article.
    private void SeedPlace(int pageId, string title = "Puerta del Sol", string language = "es")
    {
        using var db = factory.CreateDbContext();
        db.Places.Add(new Place { PageId = pageId, Title = title, Language = language, Lat = 40.4169, Lon = -3.7035 });
        db.SaveChanges();
    }

    [Fact]
    public async Task Story_IsGeneratedOnce_InSpanish_ThenServedFromTheDatabase()
    {
        SeedPlace(101);
        var wikipedia = SpanishArticle();
        var writer = new FakeStoryWriter();
        var client = CreateClient(wikipedia, writer);

        var first = await client.GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/101/story");
        var second = await client.GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/101/story");

        Assert.Equal("Puerta del Sol", first!.Title);
        Assert.StartsWith("¡Bienvenido a Puerta del Sol!", first.Text);
        Assert.Equal("es", first.Language);
        Assert.Equal("/api/places/101/story/audio", first.AudioUrl);
        Assert.Equal("https://es.wikipedia.org/wiki/Puerta_del_Sol", first.WikipediaUrl);
        Assert.Equal(first, second);
        Assert.Equal(1, writer.Calls);
        Assert.Equal("es", writer.LastLanguage);
        Assert.Equal(1, wikipedia.ArticleCalls);

        using var db = factory.CreateDbContext();
        var story = db.Stories.Single(s => s.PageId == 101);
        Assert.Equal("es", story.Language);
        Assert.Equal("fake-model", story.Model);
    }

    [Fact]
    public async Task Story_ForAnEnglishOnlyPlace_IsWrittenInSpanish_FromTheEnglishArticle()
    {
        SeedPlace(112, "Tower of London", "en");
        var wikipedia = new FakeWikipediaClient
        {
            Articles = { [("en", "Tower of London")] = new WikipediaArticle("en", "Tower of London", EnglishText, null, null) },
        };
        var writer = new FakeStoryWriter();

        var story = await CreateClient(wikipedia, writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/112/story");

        Assert.Equal("es", writer.LastLanguage);
        Assert.Equal("es", story!.Language);
        Assert.Equal("https://en.wikipedia.org/wiki/Tower_of_London", story.WikipediaUrl);
    }

    [Fact]
    public async Task Story_SavedEarlier_DoesNotCallWikipediaOrTheAi()
    {
        SeedPlace(102, "Plaza Mayor");
        using (var db = factory.CreateDbContext())
        {
            db.Stories.Add(new Story
            {
                PageId = 102, Language = "es", Text = "Historia guardada.", Model = "m",
                PromptVersion = StoryPrompt.Version,
            });
            db.SaveChanges();
        }
        var wikipedia = new FakeWikipediaClient();
        var writer = new FakeStoryWriter();

        var story = await CreateClient(wikipedia, writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/102/story");

        Assert.Equal(new StoryEndpoints.StoryResponse(102, "Plaza Mayor", "Historia guardada.", "es",
            "https://es.wikipedia.org/wiki/Plaza_Mayor", "/api/places/102/story/audio"), story);
        Assert.Equal(0, wikipedia.ArticleCalls);
        Assert.Equal(0, writer.Calls);
    }

    [Fact]
    public async Task Story_SavedInAnotherLanguage_IsNotUsed()
    {
        // An English story from before the switch to Spanish: a Spanish one is written instead.
        SeedPlace(113);
        using (var db = factory.CreateDbContext())
        {
            db.Stories.Add(new Story { PageId = 113, Language = "en", Text = "Old English story.", Model = "m" });
            db.SaveChanges();
        }
        var writer = new FakeStoryWriter();

        var story = await CreateClient(SpanishArticle(), writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/113/story");

        Assert.StartsWith("¡Bienvenido", story!.Text);
        Assert.Equal(1, writer.Calls);
    }

    [Fact]
    public async Task Story_ForAPlaceTheAppNeverShowed_IsNotFound_WithoutCallingWikipediaOrTheAi()
    {
        // The article exists, but /nearby never returned this place, so it's not in the database.
        var wikipedia = SpanishArticle();
        var writer = new FakeStoryWriter();

        var response = await CreateClient(wikipedia, writer).GetAsync("/api/places/103/story");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, wikipedia.ArticleCalls);
        Assert.Equal(0, writer.Calls);
    }

    [Fact]
    public async Task Story_WhenWikipediaHasNoArticle_IsNotFound()
    {
        SeedPlace(109);
        var writer = new FakeStoryWriter();

        var response = await CreateClient(new FakeWikipediaClient(), writer).GetAsync("/api/places/109/story");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, writer.Calls);
    }

    [Theory]
    [InlineData("/api/places/0/story")]
    [InlineData("/api/places/-5/story")]
    [InlineData("/api/places/abc/story")]
    public async Task Story_WithInvalidId_IsNotFound(string url)
    {
        var response = await CreateClient(new FakeWikipediaClient(), new FakeStoryWriter()).GetAsync(url);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Story_ReturnsBadGateway_WhenWikipediaFails()
    {
        SeedPlace(104);
        var wikipedia = new FakeWikipediaClient { Error = new HttpRequestException("boom") };

        var response = await CreateClient(wikipedia, new FakeStoryWriter()).GetAsync("/api/places/104/story");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Story_WhenTheAiFails_IsTheWikipediaText_AndIsNotSaved()
    {
        SeedPlace(105);
        var writer = new FakeStoryWriter { Error = new StoryWriterException("no key") };

        var story = await CreateClient(SpanishArticle(), writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/105/story");

        Assert.Equal(SpanishText, story!.Text);
        // Not saved, so there is no audio: the phone reads it with its own voice.
        Assert.Null(story.AudioUrl);
        Assert.Equal("es", story.Language);
        using var db = factory.CreateDbContext();
        Assert.False(db.Stories.Any(s => s.PageId == 105));
    }

    [Fact]
    public async Task Story_WhenTheAiFails_ForAnEnglishOnlyPlace_IsTheEnglishText_InEnglish()
    {
        // The phone reads it with an English voice: a Spanish voice reading English is hard to understand.
        SeedPlace(114, "Tower of London", "en");
        var wikipedia = new FakeWikipediaClient
        {
            Articles = { [("en", "Tower of London")] = new WikipediaArticle("en", "Tower of London", EnglishText, null, null) },
        };
        var writer = new FakeStoryWriter { Error = new StoryWriterException("quota") };

        var story = await CreateClient(wikipedia, writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/114/story");

        Assert.Equal(EnglishText, story!.Text);
        Assert.Equal("en", story.Language);
    }

    [Fact]
    public async Task Story_SavedByAParallelRequest_IsReturnedInsteadOfOurs()
    {
        SeedPlace(106);
        // While "we" wait for the AI, another request saves its story for the same place.
        var writer = new RacingStoryWriter(factory, 106);

        var story = await CreateClient(SpanishArticle(), writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/106/story");

        Assert.Equal("La historia de la otra petición.", story!.Text);
        using var db = factory.CreateDbContext();
        Assert.Single(db.Stories, s => s.PageId == 106);
    }

    [Fact]
    public async Task Story_ReturnsServiceUnavailable_WhenTheDatabaseIsDown_WithoutCallingTheAi()
    {
        var writer = new FakeStoryWriter();
        var client = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<IWikipediaClient>(SpanishArticle());
            services.AddSingleton<IStoryWriter>(writer);
            // A database file in a folder that doesn't exist: every query fails to open it.
            services.RemoveAll<DbContextOptions<TourGuideDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<TourGuideDbContext>>();
            services.AddDbContext<TourGuideDbContext>(options =>
                options.UseSqlite("Data Source=Z:/no/such/folder/tourguide.db;Mode=ReadOnly"));
        })).CreateClient();

        var response = await client.GetAsync("/api/places/108/story");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, writer.Calls);
    }

    [Fact]
    public async Task Story_ReturnsServiceUnavailable_WhenTheDatabaseIsFrozen()
    {
        var writer = new FakeStoryWriter();
        var client = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Database:TimeoutSeconds", "1");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IWikipediaClient>(new FakeWikipediaClient());
                services.AddSingleton<IStoryWriter>(writer);
                services.RemoveAll<DbContextOptions<TourGuideDbContext>>();
                services.RemoveAll<IDbContextOptionsConfiguration<TourGuideDbContext>>();
                services.AddDbContext<TourGuideDbContext>(options => options
                    .UseSqlite("Data Source=:memory:")
                    .AddInterceptors(new FrozenDatabase()));
            });
        }).CreateClient();

        var started = DateTime.UtcNow;
        var response = await client.GetAsync("/api/places/111/story");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.InRange(DateTime.UtcNow - started, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.Equal(0, writer.Calls);
    }

    [Fact]
    public async Task Story_IsRateLimited()
    {
        // A fresh host, so other tests' requests don't count against this limit.
        var client = CreateClient(new FakeWikipediaClient(), new FakeStoryWriter());

        for (var i = 0; i < StoryEndpoints.RequestsPerMinute; i++)
        {
            var allowed = await client.GetAsync("/api/places/110/story");
            Assert.NotEqual(HttpStatusCode.TooManyRequests, allowed.StatusCode);
        }
        var rejected = await client.GetAsync("/api/places/110/story");

        Assert.Equal(HttpStatusCode.TooManyRequests, rejected.StatusCode);
    }

    [Fact]
    public async Task Story_FromAnOlderPrompt_IsReplaced_AndItsAudioIsDeleted()
    {
        SeedPlace(116);
        int storyId;
        using (var db = factory.CreateDbContext())
        {
            var old = new Story { PageId = 116, Language = "es", Text = "¡Qué alegría estar aquí contigo!", Model = "m" };
            db.Stories.Add(old);
            db.SaveChanges();
            db.StoryAudios.Add(new StoryAudio { StoryId = old.Id, Voice = "Charon", Model = "tts", Data = [1, 2, 3], ContentType = "audio/mpeg" });
            db.SaveChanges();
            storyId = old.Id;
        }
        var writer = new FakeStoryWriter();

        var story = await CreateClient(SpanishArticle(), writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/116/story");

        Assert.StartsWith("¡Bienvenido a Puerta del Sol!", story!.Text);
        Assert.Equal(1, writer.Calls);
        using var check = factory.CreateDbContext();
        var saved = check.Stories.Single(s => s.PageId == 116);
        Assert.Equal((StoryPrompt.Version, "fake-model"), (saved.PromptVersion, saved.Model));
        // A new id: a recording of the old text that finishes late has no story to be saved for.
        Assert.NotEqual(storyId, saved.Id);
        Assert.StartsWith("¡Bienvenido", saved.Text);
        // The recording read the old text: it's recorded again on the next Listen.
        Assert.False(check.StoryAudios.Any(a => a.StoryId == storyId));
    }

    [Fact]
    public async Task Story_FromAnOlderPrompt_IsStillServed_WhenWikipediaFails()
    {
        SeedPlace(118);
        using (var db = factory.CreateDbContext())
        {
            db.Stories.Add(new Story { PageId = 118, Language = "es", Text = "Historia antigua.", Model = "m" });
            db.SaveChanges();
        }
        var wikipedia = new FakeWikipediaClient { Error = new HttpRequestException("down") };

        var story = await CreateClient(wikipedia, new FakeStoryWriter())
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/118/story");

        Assert.Equal("Historia antigua.", story!.Text);
    }

    [Fact]
    public async Task Story_FromAnOlderPrompt_RewrittenByAParallelRequest_IsReturnedInsteadOfOurs()
    {
        SeedPlace(119);
        using (var db = factory.CreateDbContext())
        {
            db.Stories.Add(new Story { PageId = 119, Language = "es", Text = "Historia antigua.", Model = "m" });
            db.SaveChanges();
        }
        // While "we" wait for the AI, another request replaces the old story with a current one.
        var writer = new RacingRewriter(factory, 119);

        var story = await CreateClient(SpanishArticle(), writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/119/story");

        Assert.Equal("La reescritura de la otra petición.", story!.Text);
        using var check = factory.CreateDbContext();
        Assert.Equal("La reescritura de la otra petición.", check.Stories.Single(s => s.PageId == 119).Text);
    }

    private class RacingRewriter(TourGuideApiFactory factory, int pageId) : IStoryWriter
    {
        public Task<WrittenStory> WriteAsync(
            WikipediaArticle article, string language, CancellationToken cancellationToken = default)
        {
            using var db = factory.CreateDbContext();
            db.Stories.RemoveRange(db.Stories.Where(s => s.PageId == pageId));
            db.Stories.Add(new Story
            {
                PageId = pageId, Language = language, Text = "La reescritura de la otra petición.", Model = "other",
                PromptVersion = StoryPrompt.Version,
            });
            db.SaveChanges();
            return Task.FromResult(new WrittenStory("Nuestra reescritura.", "fake-model"));
        }
    }

    [Fact]
    public async Task Story_FromAnOlderPrompt_IsStillServed_WhenTheAiFails()
    {
        SeedPlace(117);
        using (var db = factory.CreateDbContext())
        {
            db.Stories.Add(new Story { PageId = 117, Language = "es", Text = "Historia antigua.", Model = "m" });
            db.SaveChanges();
        }
        var writer = new FakeStoryWriter { Error = new StoryWriterException("quota") };

        var story = await CreateClient(SpanishArticle(), writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/117/story");

        Assert.Equal("Historia antigua.", story!.Text);
        Assert.Equal("/api/places/117/story/audio", story.AudioUrl);
    }

    [Fact]
    public async Task Story_HasNoAudioUrl_WhenTheVoiceHasNoKey()
    {
        SeedPlace(115);
        var client = CreateClient(SpanishArticle(), new FakeStoryWriter(), new FakeSpeechWriter { IsConfigured = false });

        var story = await client.GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/115/story");

        Assert.NotNull(story!.Text);
        Assert.Null(story.AudioUrl);
    }

    private HttpClient CreateClient(IWikipediaClient wikipedia, IStoryWriter writer, ISpeechWriter? voice = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(wikipedia);
            services.AddSingleton(writer);
            services.AddSingleton(voice ?? new FakeSpeechWriter());
        })).CreateClient();

    private class RacingStoryWriter(TourGuideApiFactory factory, int pageId) : IStoryWriter
    {
        public Task<WrittenStory> WriteAsync(
            WikipediaArticle article, string language, CancellationToken cancellationToken = default)
        {
            using var db = factory.CreateDbContext();
            db.Stories.Add(new Story
            {
                PageId = pageId, Language = language, Text = "La historia de la otra petición.", Model = "other",
            });
            db.SaveChanges();
            return Task.FromResult(new WrittenStory("Nuestra historia.", "fake-model"));
        }
    }
}

// Like a frozen MySQL: every query waits and never answers (long enough to outlast the test).
internal class FrozenDatabase : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
{
    public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>>
        ReaderExecutingAsync(
            System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result,
            CancellationToken cancellationToken = default)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
        return result;
    }

    // Deletes and updates (ExecuteDelete, ExecuteUpdate) freeze too.
    public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>>
        NonQueryExecutingAsync(
            System.Data.Common.DbCommand command,
            Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
    {
        await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
        return result;
    }
}
