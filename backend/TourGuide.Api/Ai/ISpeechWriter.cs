namespace TourGuide.Api.Ai;

public interface ISpeechWriter
{
    // The voice it reads with. Saved audio is looked up by story and voice.
    string Voice { get; }

    // False without a key: stories then get no audioUrl, and the phone uses its own voice at once.
    bool IsConfigured { get; }

    // Reads a story aloud. Returns a WAV file.
    // Throws StoryWriterException when the speech service is not configured or fails.
    Task<SpokenStory> SpeakAsync(string text, CancellationToken cancellationToken = default);
}

// Model: which model made the audio, saved with it.
public record SpokenStory(byte[] Wav, string Model);
