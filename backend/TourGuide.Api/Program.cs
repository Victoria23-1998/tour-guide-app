using Anthropic;
using Microsoft.Extensions.Options;
using TourGuide.Api.Ai;
using TourGuide.Api.Cors;
using TourGuide.Api.Data;
using TourGuide.Api.Places;
using TourGuide.Api.Stories;
using TourGuide.Api.Wikipedia;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

// ValidateOnStart: a bad "Wikipedia" config stops the app at startup, not on the first request.
builder.Services.AddOptions<WikipediaOptions>()
    .Bind(builder.Configuration.GetSection(WikipediaOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddFrontendCors(builder.Configuration);

builder.Services.AddTourGuideDatabase(builder.Configuration);
builder.Services.AddScoped<IPlaceStore, PlaceStore>();

builder.Services.AddHttpClient<IWikipediaClient, WikipediaClient>((services, client) =>
{
    var options = services.GetRequiredService<IOptions<WikipediaOptions>>().Value;
    client.BaseAddress = new Uri(options.BaseUrl);
    client.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
    client.Timeout = TimeSpan.FromSeconds(10);
});

builder.Services.AddOptions<AiOptions>()
    .Bind(builder.Configuration.GetSection(AiOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// One client for the whole app; it is thread-safe and reuses connections.
builder.Services.AddSingleton(services =>
{
    var options = services.GetRequiredService<IOptions<AiOptions>>().Value;
    var timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
    // Without a configured key, the SDK reads ANTHROPIC_API_KEY from the environment.
    return string.IsNullOrWhiteSpace(options.ApiKey)
        ? new AnthropicClient { Timeout = timeout, MaxRetries = 1 }
        : new AnthropicClient { ApiKey = options.ApiKey, Timeout = timeout, MaxRetries = 1 };
});
builder.Services.AddScoped<IStoryWriter, ClaudeStoryWriter>();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    // Not in Development: the Angular dev proxy calls http://localhost:5063, and a redirect to
    // https://localhost:7072 would reach the browser (on a phone, "localhost" is the phone itself).
    app.UseHttpsRedirection();
}

app.UseCors();

app.MapPlacesEndpoints();
app.MapStoryEndpoints();

app.Run();

// Lets the test project start the app with WebApplicationFactory<Program>.
public partial class Program;
