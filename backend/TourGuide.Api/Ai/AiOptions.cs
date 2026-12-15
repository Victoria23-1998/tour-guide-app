using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Ai;

// Which AI writes the stories.
public class AiOptions
{
    public const string SectionName = "Ai";
    public const string Gemini = "Gemini";
    public const string Claude = "Claude";

    // Gemini has a free tier (a Google AI Studio key, no card). Claude needs a paid Anthropic key.
    [Required, AllowedValues(Gemini, Claude)]
    public string Provider { get; set; } = Gemini;
}
