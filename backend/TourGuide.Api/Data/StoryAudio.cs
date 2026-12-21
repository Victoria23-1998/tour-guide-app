namespace TourGuide.Api.Data;

// A story read aloud by a text-to-speech model. Made once per story and voice, then read from the database.
// No timestamps, like Place and Story: they would show when a user was near the place.
public class StoryAudio
{
    public const int VoiceMaxLength = 50;
    public const int ModelMaxLength = 100;
    public const int ContentTypeMaxLength = 50;

    public int Id { get; set; }
    public int StoryId { get; set; }
    public Story Story { get; set; } = null!;

    public required string Voice { get; set; }
    public required string Model { get; set; }
    // MP3 (about 200 KB for 30 s of speech), or WAV (about 1.6 MB) when the conversion failed.
    public required byte[] Data { get; set; }
    // "audio/mpeg" or "audio/wav".
    public required string ContentType { get; set; }
}
