using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Options;

namespace TourGuide.Api.Proxy;

public class ProxyOptions
{
    public const string SectionName = "Proxy";

    // True only behind Caddy (compose.prod.yaml). Without a proxy in front, anyone could send X-Forwarded-For
    // and pick their own rate-limit bucket.
    public bool TrustForwardedHeaders { get; set; }
}

// In production the API sits behind Caddy (compose.prod.yaml), which handles HTTPS and forwards requests.
// Without this, every request would look like it came from Caddy over plain HTTP: all users would share one
// rate-limit bucket, and HTTPS redirection would not know the visitor already uses HTTPS.
public static class ProxyExtensions
{
    public static IServiceCollection AddReverseProxy(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ProxyOptions>()
            .Bind(configuration.GetSection(ProxyOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            // Caddy's address on the Docker network isn't known in advance. That's safe here because the API
            // has no published port: Caddy is the only thing that can reach it. Caddy replaces any
            // X-Forwarded-For a visitor sends with the visitor's real address.
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
            options.ForwardLimit = 1;
        });
        return services;
    }

    public static WebApplication UseReverseProxy(this WebApplication app)
    {
        if (app.Services.GetRequiredService<IOptions<ProxyOptions>>().Value.TrustForwardedHeaders)
        {
            app.UseForwardedHeaders();
        }
        return app;
    }
}
