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

        // One client for the whole app; it is thread-safe and reuses connections.
        services.AddSingleton(provider =>
        {
            var options = provider.GetRequiredService<IOptions<AiOptions>>().Value;
            var timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            // Without a configured key, the SDK reads ANTHROPIC_API_KEY from the environment.
            return string.IsNullOrWhiteSpace(options.ApiKey)
                ? new AnthropicClient { Timeout = timeout, MaxRetries = 1 }
                : new AnthropicClient { ApiKey = options.ApiKey, Timeout = timeout, MaxRetries = 1 };
        });
        services.AddScoped<IStoryWriter, ClaudeStoryWriter>();

        return services;
    }
}
