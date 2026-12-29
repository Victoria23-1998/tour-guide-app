using Microsoft.AspNetCore.HttpOverrides;

namespace TourGuide.Api.Proxy;

// In production the API sits behind Caddy (compose.prod.yaml), which handles HTTPS and forwards requests.
// Without this, every request would look like it came from Caddy over plain HTTP: all users would share one
// rate-limit bucket, and HTTPS redirection would not know the visitor already uses HTTPS.
public static class ProxyExtensions
{
    public const string SectionName = "Proxy";

    public static IServiceCollection AddReverseProxy(this IServiceCollection services)
    {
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

    // Only when Proxy:TrustForwardedHeaders is true (set in compose.prod.yaml). Without a proxy in front,
    // anyone could send X-Forwarded-For and pick their own rate-limit bucket.
    public static WebApplication UseReverseProxy(this WebApplication app)
    {
        if (app.Configuration.GetValue<bool>($"{SectionName}:TrustForwardedHeaders"))
        {
            app.UseForwardedHeaders();
        }
        return app;
    }
}
