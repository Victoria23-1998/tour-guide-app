using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Ai;

// Used when Ai:Provider is "Claude".
public class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    // In development this comes from user-secrets, never from appsettings.json:
    // dotnet user-secrets set "Anthropic:ApiKey" "sk-ant-..."
    // When empty, the Anthropic SDK falls back to the ANTHROPIC_API_KEY environment variable.
    public string? ApiKey { get; set; }

    [Required]
    public string Model { get; set; } = "claude-opus-5-5";

    // A story request waits for this; the SDK retries once on 429/5xx/network errors.
    [Range(5, 120)]
    public int TimeoutSeconds { get; set; } = 45;
}
