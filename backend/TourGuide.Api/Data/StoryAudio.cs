namespace TourGuide.Api.Data;

// A story read aloud by a text-to-speech model, as a WAV file. Made once per story and voice, then read from
// the database. No timestamps, like Place and Story: they would show when a user was near the place.
public class StoryAudio
{
    public const int VoiceMaxLength = 50;
    public const int ModelMaxLength = 100;

    public int Id { get; set; }
    public int StoryId { get; set; }
    public Story Story { get; set; } = null!;

    public required string Voice { get; set; }
    public required string Model { get; set; }
    // About 2.5 MB for a minute of speech (24 kHz, 16-bit, mono).
    public required byte[] Wav { get; set; }
}
