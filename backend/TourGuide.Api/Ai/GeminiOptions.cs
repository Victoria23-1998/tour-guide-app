using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Ai;

// Used when Ai:Provider is "Gemini" (the default).
public class GeminiOptions
{
    public const string SectionName = "Gemini";

    // A free key from https://aistudio.google.com ("Get API key"). In development it comes from user-secrets,
    // never from appsettings.json: dotnet user-secrets set "Gemini:ApiKey" "..."
    // Without a key, stories use the Wikipedia text.
    public string? ApiKey { get; set; }

    // Part of the request path, so only the characters of model ids are allowed.
    [Required, RegularExpression("^[a-z0-9][a-z0-9.-]*$")]
    public string Model { get; set; } = "gemini-3.5-flash-lite";

    // A story request waits for this. There is no retry: on a failure the user gets the Wikipedia text.
    [Range(5, 120)]
    public int TimeoutSeconds { get; set; } = 30;
}
