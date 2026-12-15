namespace TourGuide.Api.Data;

// An AI-generated story about a place. There is at most one per place and language,
// so each story is generated once and then read from the database.
// (The free Wikipedia-text fallback is never saved, so the AI writes the story on a later request.)
// No CreatedAt: like Place, a timestamp would show when a user was near the place.
public class Story
{
    public const int LanguageMaxLength = 10;
    public const int ModelMaxLength = 100;

    public int Id { get; set; }
    public int PageId { get; set; }
    public Place Place { get; set; } = null!;

    // e.g. "en"
    public required string Language { get; set; }
    public required string Text { get; set; }
    // The AI model that wrote the text.
    public required string Model { get; set; }
    // The StoryPrompt.Version that wrote the text. An older one is written again on the next request.
    public int PromptVersion { get; set; }
}
