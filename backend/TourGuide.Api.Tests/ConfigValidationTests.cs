using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using TourGuide.Api.Ai;
using TourGuide.Api.Audio;
using TourGuide.Api.Cors;
using TourGuide.Api.Data;
using TourGuide.Api.Proxy;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Tests;

// Bad configuration must stop the app at startup (ValidateOnStart). These tests run the same startup
// checks through IStartupValidator instead of starting the app: WebApplicationFactory sometimes reports
// a failed start as ObjectDisposedException, which made the tests flaky.
public class ConfigValidationTests
{
    private static readonly Dictionary<string, string?> ValidSettings = new()
    {
        ["Cors:AllowedOrigins:0"] = "http://localhost:4200",
        ["ConnectionStrings:TourGuide"] = "server=localhost",
    };

    [Fact]
    public void ValidConfiguration_Passes()
    {
        Validate([]);
    }

    [Theory]
    [InlineData("Wikipedia:SearchLanguage", "")]
    [InlineData("Wikipedia:SearchLanguage", "EN")]
    [InlineData("Wikipedia:PreferredLanguage", "es.evil.example/x")]
    [InlineData("Wikipedia:PreferredLanguage", "")]
    [InlineData("Wikipedia:PreferredLanguage", "es-")]
    [InlineData("Wikipedia:PreferredLanguage", "e--s")]
    [InlineData("Wikipedia:PreferredLanguage", "abc-defghijk")]
    [InlineData("Wikipedia:UserAgent", "")]
    [InlineData("Cors:AllowedOrigins:0", "http://localhost:4200/")]
    [InlineData("Cors:AllowedOrigins:0", "http://localhost:4200/app")]
    [InlineData("Cors:AllowedOrigins:0", "localhost:4200")]
    [InlineData("Cors:AllowedOrigins:0", "ftp://localhost:4200")]
    [InlineData("Cors:AllowedOrigins:0", "")]
    [InlineData("ConnectionStrings:TourGuide", "")]
    [InlineData("Anthropic:Model", "")]
    [InlineData("Anthropic:TimeoutSeconds", "0")]
    [InlineData("Ai:Provider", "OpenAI")]
    [InlineData("Gemini:Model", "")]
    [InlineData("Gemini:Model", "../files")]
    [InlineData("Gemini:TimeoutSeconds", "0")]
    [InlineData("Gemini:SpeechModel", "../files")]
    [InlineData("Gemini:Voice", "Charon/../x")]
    [InlineData("Gemini:Voice", "")]
    [InlineData("Gemini:SpeechTimeoutSeconds", "0")]
    [InlineData("Database:TimeoutSeconds", "0")]
    [InlineData("Audio:LamePath", "")]
    [InlineData("Audio:Mp3Bitrate", "8")]
    [InlineData("Audio:EncodeTimeoutSeconds", "0")]
    public void InvalidSetting_StopsTheApp(string key, string value)
    {
        Assert.Throws<OptionsValidationException>(() => Validate(new() { [key] = value }));
    }

    [Fact]
    public void CorsSettings_WithNoOrigins_AreInvalid()
    {
        // An empty array can't be expressed by overriding configuration, so validate the settings directly.
        var settings = new CorsSettings { AllowedOrigins = [] };

        var valid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(
            settings, new(settings), [], validateAllProperties: true);

        Assert.False(valid);
    }

    // Registers the app's validated options like Program.cs does, then runs the startup checks.
    private static void Validate(Dictionary<string, string?> overrides)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(ValidSettings)
            .AddInMemoryCollection(overrides)
            .Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddWikipedia(configuration);
        services.AddFrontendCors(configuration);
        services.AddTourGuideDatabase(configuration);
        services.AddStoryWriter(configuration);
        services.AddAudioEncoder(configuration);
        services.AddReverseProxy(configuration);

        using var provider = services.BuildServiceProvider();
        provider.GetRequiredService<IStartupValidator>().Validate();
    }
}
