using Microsoft.Extensions.Options;

namespace TourGuide.Api.Wikipedia;

public static class WikipediaExtensions
{
    public static IServiceCollection AddWikipedia(this IServiceCollection services, IConfiguration configuration)
    {
        // ValidateOnStart: a bad "Wikipedia" config stops the app at startup, not on the first request.
        services.AddOptions<WikipediaOptions>()
            .Bind(configuration.GetSection(WikipediaOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient<IWikipediaClient, WikipediaClient>((provider, client) =>
        {
            var options = provider.GetRequiredService<IOptions<WikipediaOptions>>().Value;
            // No BaseAddress: requests go to the Wikipedia of each language (WikipediaOptions.ApiUrl).
            client.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        return services;
    }
}
