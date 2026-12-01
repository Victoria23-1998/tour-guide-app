using System.Net;
using Microsoft.Extensions.DependencyInjection;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Tests;

public class CorsTests(TourGuideApiFactory factory)
    : IClassFixture<TourGuideApiFactory>
{
    private const string FrontendOrigin = "http://localhost:4200";
    private const string NearbyUrl = "/api/places/nearby?lat=40.4168&lon=-3.7038";

    [Fact]
    public async Task Get_FromFrontendOrigin_ReturnsAllowOriginHeader()
    {
        var response = await SendAsync(HttpMethod.Get, FrontendOrigin);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(FrontendOrigin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
    }

    [Fact]
    public async Task Get_FromOtherOrigin_HasNoCorsHeaders()
    {
        var response = await SendAsync(HttpMethod.Get, "https://evil.example");

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Preflight_FromFrontendOrigin_AllowsGet()
    {
        var response = await SendAsync(HttpMethod.Options, FrontendOrigin, requestMethod: "GET");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(FrontendOrigin, Assert.Single(response.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("GET", response.Headers.GetValues("Access-Control-Allow-Methods"));
    }

    [Fact]
    public async Task Preflight_ForPost_IsNotAllowed()
    {
        var response = await SendAsync(HttpMethod.Options, FrontendOrigin, requestMethod: "POST");

        // The browser blocks the request because POST is not in the allowed methods.
        var allowed = response.Headers.TryGetValues("Access-Control-Allow-Methods", out var methods)
            ? string.Join(",", methods)
            : "";
        Assert.DoesNotContain("POST", allowed);
    }

    // Invalid origins are tested in ConfigValidationTests.

    private async Task<HttpResponseMessage> SendAsync(
        HttpMethod method, string origin, string? requestMethod = null)
    {
        var client = factory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
                services.AddSingleton<IWikipediaClient>(new FakeWikipediaClient())))
            .CreateClient();

        var request = new HttpRequestMessage(method, NearbyUrl);
        request.Headers.Add("Origin", origin);
        if (requestMethod is not null)
        {
            request.Headers.Add("Access-Control-Request-Method", requestMethod);
        }
        return await client.SendAsync(request);
    }
}
