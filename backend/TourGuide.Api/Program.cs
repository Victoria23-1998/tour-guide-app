using TourGuide.Api.Ai;
using TourGuide.Api.Audio;
using TourGuide.Api.Cors;
using TourGuide.Api.Data;
using TourGuide.Api.Places;
using TourGuide.Api.Stories;
using TourGuide.Api.Wikipedia;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
// Learn more about configuring OpenAPI at https://aka.ms/aspnet/openapi
builder.Services.AddOpenApi();

builder.Services.AddWikipedia(builder.Configuration);
builder.Services.AddFrontendCors(builder.Configuration);
builder.Services.AddTourGuideDatabase(builder.Configuration);
builder.Services.AddStoryWriter(builder.Configuration);
builder.Services.AddAudioEncoder(builder.Configuration);
builder.Services.AddPlaces();
builder.Services.AddStoryRateLimiter();

var app = builder.Build();

app.MigrateDatabaseIfConfigured();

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
app.UseRateLimiter();

app.MapPlacesEndpoints();
app.MapStoryEndpoints();

app.Run();

// Lets the test project start the app with WebApplicationFactory<Program>.
public partial class Program;
