using Anthropic;
using Microsoft.Extensions.Options;

namespace TourGuide.Api.Ai;

public static class AiExtensions
{
    public static IServiceCollection AddStoryWriter(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AiOptions>()
            .Bind(configuration.GetSection(AiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<GeminiOptions>()
            .Bind(configuration.GetSection(GeminiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<AnthropicOptions>()
            .Bind(configuration.GetSection(AnthropicOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient<GeminiStoryWriter>((provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<GeminiOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
        });
        // The voice always comes from Gemini (free), whichever AI writes the text.
        services.AddHttpClient<ISpeechWriter, GeminiSpeechWriter>((provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<GeminiOptions>>().Value;
            client.Timeout = TimeSpan.FromSeconds(options.SpeechTimeoutSeconds);
        });

        // One Anthropic client for the whole app; it is thread-safe and reuses connections.
        // Only created when Claude is the provider.
        services.AddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<AnthropicOptions>>().Value;
            var timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            // Without a configured key, the SDK reads ANTHROPIC_API_KEY from the environment.
            return string.IsNullOrWhiteSpace(options.ApiKey)
                ? new AnthropicClient { Timeout = timeout, MaxRetries = 1 }
                : new AnthropicClient { ApiKey = options.ApiKey, Timeout = timeout, MaxRetries = 1 };
        });
        services.AddScoped<ClaudeStoryWriter>();

        services.AddScoped<IStoryWriter>(provider =>
            provider.GetRequiredService<IOptions<AiOptions>>().Value.Provider == AiOptions.Claude
                ? provider.GetRequiredService<ClaudeStoryWriter>()
                : provider.GetRequiredService<GeminiStoryWriter>());

        return services;
    }
}
