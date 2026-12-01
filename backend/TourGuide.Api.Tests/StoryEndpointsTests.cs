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
public class StoryEndpointsTests(TourGuideApiFactory factory) : IClassFixture<TourGuideApiFactory>
{
    private static WikipediaArticle Article(int pageId, string title = "Puerta del Sol") =>
        new(pageId, title, "The Puerta del Sol is a public square in Madrid.", 40.4169, -3.7035);

    [Fact]
    public async Task Story_IsGeneratedOnce_ThenServedFromTheDatabase()
    {
        var wikipedia = new FakeWikipediaClient { Articles = { [101] = Article(101) } };
        var writer = new FakeStoryWriter();
        var client = CreateClient(wikipedia, writer);

        var first = await client.GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/101/story");
        var second = await client.GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/101/story");

        Assert.Equal("Puerta del Sol", first!.Title);
        Assert.StartsWith("Welcome to Puerta del Sol!", first.Text);
        Assert.Equal("https://en.wikipedia.org/?curid=101", first.WikipediaUrl);
        Assert.Equal(first, second);
        Assert.Equal(1, writer.Calls);
        Assert.Equal(1, wikipedia.ArticleCalls);

        using var db = factory.CreateDbContext();
        var story = db.Stories.Include(s => s.Place).Single(s => s.PageId == 101);
        Assert.Equal("en", story.Language);
        Assert.Equal("fake-model", story.Model);
        Assert.Equal(40.4169, story.Place.Lat);
    }

    [Fact]
    public async Task Story_SavedEarlier_DoesNotCallWikipediaOrTheAi()
    {
        using (var db = factory.CreateDbContext())
        {
            db.Places.Add(new Place { PageId = 102, Title = "Plaza Mayor", Lat = 40.4155, Lon = -3.7074 });
            db.Stories.Add(new Story { PageId = 102, Language = "en", Text = "Saved story.", Model = "m" });
            db.SaveChanges();
        }
        var wikipedia = new FakeWikipediaClient();
        var writer = new FakeStoryWriter();

        var story = await CreateClient(wikipedia, writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/102/story");

        Assert.Equal(new StoryEndpoints.StoryResponse(102, "Plaza Mayor", "Saved story.",
            "https://en.wikipedia.org/?curid=102"), story);
        Assert.Equal(0, wikipedia.ArticleCalls);
        Assert.Equal(0, writer.Calls);
    }

    [Fact]
    public async Task Story_ForUnknownPage_IsNotFound()
    {
        var writer = new FakeStoryWriter();

        var response = await CreateClient(new FakeWikipediaClient(), writer).GetAsync("/api/places/103/story");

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
        var wikipedia = new FakeWikipediaClient { Error = new HttpRequestException("boom") };

        var response = await CreateClient(wikipedia, new FakeStoryWriter()).GetAsync("/api/places/104/story");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
    }

    [Fact]
    public async Task Story_ReturnsBadGateway_WhenTheAiFails_AndSavesNothing()
    {
        var wikipedia = new FakeWikipediaClient { Articles = { [105] = Article(105) } };
        var writer = new FakeStoryWriter { Error = new StoryWriterException("down") };

        var response = await CreateClient(wikipedia, writer).GetAsync("/api/places/105/story");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        using var db = factory.CreateDbContext();
        Assert.False(db.Stories.Any(s => s.PageId == 105));
    }

    [Fact]
    public async Task Story_SavedByAParallelRequest_IsReturnedInsteadOfOurs()
    {
        var wikipedia = new FakeWikipediaClient { Articles = { [106] = Article(106) } };
        // While "we" wait for the AI, another request saves its story for the same place.
        var writer = new RacingStoryWriter(factory);

        var story = await CreateClient(wikipedia, writer)
            .GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/106/story");

        Assert.Equal("The other request's story.", story!.Text);
        using var db = factory.CreateDbContext();
        Assert.Single(db.Stories, s => s.PageId == 106);
    }

    [Fact]
    public async Task Story_UsesTheConfiguredWikipediaHost_ForTheLink()
    {
        var wikipedia = new FakeWikipediaClient { Articles = { [107] = Article(107) } };
        var client = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Wikipedia:BaseUrl", "https://es.wikipedia.org/w/api.php");
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IWikipediaClient>(wikipedia);
                services.AddSingleton<IStoryWriter>(new FakeStoryWriter());
            });
        }).CreateClient();

        var story = await client.GetFromJsonAsync<StoryEndpoints.StoryResponse>("/api/places/107/story");

        Assert.Equal("https://es.wikipedia.org/?curid=107", story!.WikipediaUrl);
    }

    [Fact]
    public async Task Story_ReturnsServiceUnavailable_WhenTheDatabaseIsDown_WithoutCallingTheAi()
    {
        var writer = new FakeStoryWriter();
        var client = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<IWikipediaClient>(new FakeWikipediaClient { Articles = { [108] = Article(108) } });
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

    private HttpClient CreateClient(IWikipediaClient wikipedia, IStoryWriter writer) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(wikipedia);
            services.AddSingleton(writer);
        })).CreateClient();

    private class RacingStoryWriter(TourGuideApiFactory factory) : IStoryWriter
    {
        public Task<WrittenStory> WriteAsync(WikipediaArticle article, CancellationToken cancellationToken = default)
        {
            using var db = factory.CreateDbContext();
            db.Places.Add(new Place { PageId = article.PageId, Title = article.Title });
            db.Stories.Add(new Story
            {
                PageId = article.PageId, Language = "en", Text = "The other request's story.", Model = "other",
            });
            db.SaveChanges();
            return Task.FromResult(new WrittenStory("Our story.", "fake-model"));
        }
    }
}
