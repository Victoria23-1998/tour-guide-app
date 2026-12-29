using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using TourGuide.Api.Ai;
using TourGuide.Api.Stories;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Tests;

// In production Caddy forwards every request, so the API must take the visitor's address from X-Forwarded-For.
public class ProxyTests(TourGuideApiFactory factory) : IClassFixture<TourGuideApiFactory>
{
    [Theory]
    [InlineData("true", false)] // Behind Caddy: each visitor has their own limit.
    [InlineData("false", true)] // No proxy: the header is ignored, so nobody can pick their own bucket.
    public async Task RateLimit_UsesTheForwardedAddress_OnlyBehindTheProxy(string trust, bool secondVisitorLimited)
    {
        var client = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Proxy:TrustForwardedHeaders", trust);
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<IWikipediaClient>(new FakeWikipediaClient());
                services.AddSingleton<IStoryWriter>(new FakeStoryWriter());
                services.AddSingleton<ISpeechWriter>(new FakeSpeechWriter());
            });
        }).CreateClient();

        for (var i = 0; i < StoryEndpoints.RequestsPerMinute; i++)
        {
            await Get(client, "203.0.113.1");
        }
        var first = await Get(client, "203.0.113.1");
        var second = await Get(client, "203.0.113.2");

        Assert.Equal(HttpStatusCode.TooManyRequests, first.StatusCode);
        Assert.Equal(secondVisitorLimited, second.StatusCode == HttpStatusCode.TooManyRequests);
    }

    private static Task<HttpResponseMessage> Get(HttpClient client, string visitor)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/places/301/story");
        request.Headers.Add("X-Forwarded-For", visitor);
        request.Headers.Add("X-Forwarded-Proto", "https");
        return client.SendAsync(request);
    }
}
