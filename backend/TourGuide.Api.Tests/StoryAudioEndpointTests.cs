using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using TourGuide.Api.Ai;
using TourGuide.Api.Data;

namespace TourGuide.Api.Tests;

// The database is shared by the tests in this class, so each test uses its own page ids.
public class StoryAudioEndpointTests(TourGuideApiFactory factory) : IClassFixture<TourGuideApiFactory>
{
    private const string StoryText = "La Puerta del Sol es una plaza de Madrid.";

    // A place with a saved AI story, as GET /story leaves it.
    private void SeedStory(int pageId, string language = "es")
    {
        using var db = factory.CreateDbContext();
        db.Places.Add(new Place { PageId = pageId, Title = "Puerta del Sol", Language = "es", Lat = 40.4, Lon = -3.7 });
        db.Stories.Add(new Story { PageId = pageId, Language = language, Text = StoryText, Model = "m" });
        db.SaveChanges();
    }

    [Fact]
    public async Task Audio_IsMadeOnce_ThenServedFromTheDatabase()
    {
        SeedStory(201);
        var voice = new FakeSpeechWriter();
        var client = CreateClient(voice);

        var first = await client.GetAsync("/api/places/201/story/audio");
        var second = await client.GetAsync("/api/places/201/story/audio");

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("audio/mpeg", first.Content.Headers.ContentType?.MediaType);
        var wav = await first.Content.ReadAsByteArrayAsync();
        Assert.Equal($"MP3:RIFF TestVoice: {StoryText}", System.Text.Encoding.UTF8.GetString(wav));
        Assert.Equal(wav, await second.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, voice.Calls);

        using var db = factory.CreateDbContext();
        var saved = db.StoryAudios.Include(a => a.Story).Single(a => a.Story.PageId == 201);
        Assert.Equal(("TestVoice", "fake-tts"), (saved.Voice, saved.Model));
    }

    [Fact]
    public async Task Audio_ForAnotherVoice_IsMadeAgain()
    {
        SeedStory(202);
        await CreateClient(new FakeSpeechWriter { Voice = "Charon" }).GetAsync("/api/places/202/story/audio");
        var other = new FakeSpeechWriter { Voice = "Sulafat" };

        var response = await CreateClient(other).GetAsync("/api/places/202/story/audio");

        Assert.StartsWith("MP3:RIFF Sulafat", await response.Content.ReadAsStringAsync());
        Assert.Equal(1, other.Calls);
        using var db = factory.CreateDbContext();
        Assert.Equal(2, db.StoryAudios.Count(a => a.Story.PageId == 202));
    }

    [Theory]
    [InlineData(203, null)] // A place the app showed, but its story was never written (or was only the fallback).
    [InlineData(204, "en")] // Only a story in another language.
    [InlineData(205, "none")] // Not even a place.
    public async Task Audio_WithoutASavedStory_IsNotFound_WithoutCallingTheVoice(int pageId, string? storyLanguage)
    {
        if (storyLanguage == "en")
        {
            SeedStory(pageId, "en");
        }
        else if (storyLanguage is null)
        {
            using var db = factory.CreateDbContext();
            db.Places.Add(new Place { PageId = pageId, Title = "Plaza", Language = "es", Lat = 0, Lon = 0 });
            db.SaveChanges();
        }
        var voice = new FakeSpeechWriter();

        var response = await CreateClient(voice).GetAsync($"/api/places/{pageId}/story/audio");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, voice.Calls);
    }

    [Fact]
    public async Task Audio_WhenTheVoiceFails_IsBadGateway_AndSavesNothing()
    {
        SeedStory(206);
        var voice = new FakeSpeechWriter { Error = new StoryWriterException("quota") };

        var response = await CreateClient(voice).GetAsync("/api/places/206/story/audio");

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        using var db = factory.CreateDbContext();
        Assert.False(db.StoryAudios.Any(a => a.Story.PageId == 206));
    }

    [Fact]
    public async Task Audio_WhenTheDatabaseIsDown_IsServiceUnavailable_WithoutCallingTheVoice()
    {
        var voice = new FakeSpeechWriter();
        var client = factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton<ISpeechWriter>(voice);
            services.RemoveAll<DbContextOptions<TourGuideDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<TourGuideDbContext>>();
            services.AddDbContext<TourGuideDbContext>(options =>
                options.UseSqlite("Data Source=Z:/no/such/folder/tourguide.db;Mode=ReadOnly"));
        })).CreateClient();

        var response = await client.GetAsync("/api/places/207/story/audio");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(0, voice.Calls);
    }

    [Fact]
    public async Task Audio_IsStillSaved_WhenTheListenerStopsWaiting()
    {
        // The quota is spent once Google starts recording, so the recording is kept for the next Listen.
        SeedStory(208);
        var voice = new GatedSpeechWriter();
        var client = CreateClient(voice);
        using var stop = new CancellationTokenSource();

        var request = client.GetAsync("/api/places/208/story/audio", stop.Token);
        await voice.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        voice.Finish.SetResult();

        var saved = false;
        for (var i = 0; i < 50 && !saved; i++)
        {
            await Task.Delay(100);
            using var db = factory.CreateDbContext();
            saved = db.StoryAudios.Any(a => a.Story.PageId == 208);
        }
        Assert.True(saved);
    }

    [Fact]
    public async Task Audio_HasItsOwnRateLimit()
    {
        // A fresh host: every Listen asks for the story and then the audio, so they don't share one limit.
        var client = CreateClient(new FakeSpeechWriter());
        for (var i = 0; i < Stories.StoryEndpoints.RequestsPerMinute; i++)
        {
            await client.GetAsync("/api/places/209/story");
        }

        var audio = await client.GetAsync("/api/places/209/story/audio");

        Assert.NotEqual(HttpStatusCode.TooManyRequests, audio.StatusCode);
    }

    // Records only when the test says so, to stop listening in the middle.
    private class GatedSpeechWriter : ISpeechWriter
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Finish { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string Voice => "Gated";
        public bool IsConfigured => true;

        public async Task<SpokenStory> SpeakAsync(string text, CancellationToken cancellationToken = default)
        {
            Started.SetResult();
            await Finish.Task.WaitAsync(cancellationToken);
            return new SpokenStory([82, 73, 70, 70], "gated");
        }
    }

    [Fact]
    public async Task Audio_KeepsTheWav_WhenTheEncoderFails_AndConvertsItOnALaterListen()
    {
        SeedStory(210);
        var voice = new FakeSpeechWriter();
        var encoder = new FakeAudioEncoder { Fails = true };
        var client = CreateClient(voice, encoder);

        var first = await client.GetAsync("/api/places/210/story/audio");
        Assert.Equal("audio/wav", first.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("RIFF", await first.Content.ReadAsStringAsync());
        Assert.Equal("audio/wav", SavedContentType(210));

        // LAME works again (it failed only for a moment, or the WAV is from before MP3).
        encoder.Fails = false;
        var second = await client.GetAsync("/api/places/210/story/audio");
        var third = await client.GetAsync("/api/places/210/story/audio");

        Assert.Equal("audio/mpeg", second.Content.Headers.ContentType?.MediaType);
        Assert.StartsWith("MP3:RIFF", await second.Content.ReadAsStringAsync());
        Assert.Equal("audio/mpeg", SavedContentType(210));
        Assert.Equal("audio/mpeg", third.Content.Headers.ContentType?.MediaType);
        Assert.Equal(1, voice.Calls); // Recorded once; only converted later.
        Assert.Equal(2, encoder.Calls); // The MP3 is served from the database, not converted again.
    }

    [Fact]
    public async Task Audio_KeepsTheRecording_WhenTheEncoderThrows()
    {
        // Google's recording is already paid for: an unexpected encoder error must not lose it.
        SeedStory(211);
        var client = CreateClient(new FakeSpeechWriter(), new FakeAudioEncoder { Throws = true });

        var response = await client.GetAsync("/api/places/211/story/audio");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("audio/wav", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("audio/wav", SavedContentType(211));
    }

    private string SavedContentType(int pageId)
    {
        using var db = factory.CreateDbContext();
        return db.StoryAudios.Single(a => a.Story.PageId == pageId).ContentType;
    }

    private HttpClient CreateClient(ISpeechWriter voice, FakeAudioEncoder? encoder = null) =>
        factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.AddSingleton(voice);
            services.AddSingleton<TourGuide.Api.Audio.IAudioEncoder>(encoder ?? new FakeAudioEncoder());
        })).CreateClient();
}
