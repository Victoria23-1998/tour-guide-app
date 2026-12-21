using TourGuide.Api.Ai;
using TourGuide.Api.Places;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Tests;

// Stands in for Wikipedia in endpoint tests, so tests never call the real network.
public class FakeWikipediaClient : IWikipediaClient
{
    public List<NearbyPlace> Places { get; init; } = [];
    public Exception? Error { get; init; }
    public int? LastRadius { get; private set; }

    // Keyed by (language, title), like the real lookup.
    public Dictionary<(string Language, string Title), WikipediaArticle> Articles { get; init; } = [];
    public int ArticleCalls { get; private set; }

    public Task<IReadOnlyList<NearbyPlace>> GetNearbyAsync(
        double lat, double lon, int radiusMeters, CancellationToken cancellationToken = default)
    {
        LastRadius = radiusMeters;
        return Error is null
            ? Task.FromResult<IReadOnlyList<NearbyPlace>>(Places)
            : Task.FromException<IReadOnlyList<NearbyPlace>>(Error);
    }

    public Task<WikipediaArticle?> GetArticleAsync(
        string language, string title, CancellationToken cancellationToken = default)
    {
        ArticleCalls++;
        return Error is null
            ? Task.FromResult(Articles.GetValueOrDefault((language, title)))
            : Task.FromException<WikipediaArticle?>(Error);
    }
}

// Stands in for the AI, so tests never call Gemini or Claude (or use their quota).
public class FakeStoryWriter : IStoryWriter
{
    public Exception? Error { get; init; }
    public int Calls { get; private set; }
    public string? LastLanguage { get; private set; }

    public Task<WrittenStory> WriteAsync(
        WikipediaArticle article, string language, CancellationToken cancellationToken = default)
    {
        Calls++;
        LastLanguage = language;
        return Error is null
            ? Task.FromResult(new WrittenStory($"¡Bienvenido a {article.Title}! {article.Extract}", "fake-model"))
            : Task.FromException<WrittenStory>(Error);
    }
}

// Stands in for the AI voice, so tests never call Gemini text-to-speech.
public class FakeSpeechWriter : ISpeechWriter
{
    public Exception? Error { get; init; }
    public int Calls { get; private set; }
    public string Voice { get; init; } = "TestVoice";
    public bool IsConfigured { get; init; } = true;

    public Task<SpokenStory> SpeakAsync(string text, CancellationToken cancellationToken = default)
    {
        Calls++;
        return Error is null
            ? Task.FromResult(new SpokenStory(System.Text.Encoding.UTF8.GetBytes($"RIFF {Voice}: {text}"), "fake-tts"))
            : Task.FromException<SpokenStory>(Error);
    }
}

// Stands in for LAME: tests can't count on it being installed. Like the real one, a failure returns the WAV;
// Throw simulates an unexpected error.
public class FakeAudioEncoder : TourGuide.Api.Audio.IAudioEncoder
{
    public bool Fails { get; set; }
    public bool Throws { get; set; }
    public int Calls { get; private set; }

    public Task<TourGuide.Api.Audio.EncodedAudio> EncodeAsync(byte[] wav, CancellationToken cancellationToken = default)
    {
        Calls++;
        if (Throws)
        {
            throw new ObjectDisposedException("stdin");
        }
        return Task.FromResult(Fails
            ? new TourGuide.Api.Audio.EncodedAudio(wav, "audio/wav")
            : new TourGuide.Api.Audio.EncodedAudio([.. "MP3:"u8, .. wav], "audio/mpeg"));
    }
}
