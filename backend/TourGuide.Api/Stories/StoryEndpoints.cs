using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TourGuide.Api.Ai;
using TourGuide.Api.Data;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Stories;

public static class StoryEndpoints
{
    // The MVP is English only (see README "Out of scope").
    public const string Language = "en";

    public static IEndpointRouteBuilder MapStoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/places/{pageId:int:min(1)}/story", GetStoryAsync).WithName("GetPlaceStory");
        return app;
    }

    public record StoryResponse(int PageId, string Title, string Text, string WikipediaUrl);

    private static async Task<IResult> GetStoryAsync(
        int pageId,
        TourGuideDbContext db,
        IWikipediaClient wikipedia,
        IStoryWriter storyWriter,
        IOptions<WikipediaOptions> wikipediaOptions,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(StoryEndpoints));
        var articleUrl = ArticleUrl(wikipediaOptions.Value.BaseUrl, pageId);

        // 1. Cache first: each story is generated once. If the database is down we stop here,
        // because a story we can't save would be paid for again on every request.
        Story? saved;
        try
        {
            saved = await FindStoryAsync(db, pageId, cancellationToken);
        }
        catch (DbException ex)
        {
            logger.LogError(ex, "Could not read stories from the database");
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Stories are not available",
                detail: "Please try again in a moment.");
        }

        if (saved is not null)
        {
            return Results.Ok(new StoryResponse(pageId, saved.Place.Title, saved.Text, articleUrl));
        }

        // 2. Wikipedia article.
        WikipediaArticle? article;
        try
        {
            article = await wikipedia.GetArticleAsync(pageId, cancellationToken);
        }
        // TaskCanceledException is the HttpClient timeout, unless the caller cancelled the request.
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                   && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not get Wikipedia article {PageId}", pageId);
            return Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "Wikipedia is not available",
                detail: "Could not get this place's story right now. Please try again later.");
        }

        if (article is null)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Place not found");
        }

        // 3. Ask the AI.
        WrittenStory written;
        try
        {
            written = await storyWriter.WriteAsync(article, cancellationToken);
        }
        catch (StoryWriterException)
        {
            // The writer already logged the cause.
            return Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The story could not be written",
                detail: "Please try again in a moment.");
        }

        // 4. Save it. If saving fails, still give the user the story we paid for.
        try
        {
            var text = await SaveStoryAsync(db, article, written, cancellationToken);
            return Results.Ok(new StoryResponse(pageId, article.Title, text, articleUrl));
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not save the story for page {PageId}", pageId);
            return Results.Ok(new StoryResponse(pageId, article.Title, written.Text, articleUrl));
        }
    }

    private static Task<Story?> FindStoryAsync(TourGuideDbContext db, int pageId, CancellationToken cancellationToken) =>
        db.Stories
            .Include(story => story.Place)
            .AsNoTracking()
            .FirstOrDefaultAsync(story => story.PageId == pageId && story.Language == Language, cancellationToken);

    // Returns the saved text: ours, or the one a parallel request saved first.
    private static async Task<string> SaveStoryAsync(
        TourGuideDbContext db, WikipediaArticle article, WrittenStory written, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            if (!await db.Places.AnyAsync(place => place.PageId == article.PageId, cancellationToken))
            {
                db.Places.Add(new Place
                {
                    PageId = article.PageId,
                    Title = article.Title.Length <= Place.TitleMaxLength
                        ? article.Title
                        : article.Title[..Place.TitleMaxLength],
                    Lat = article.Lat ?? 0,
                    Lon = article.Lon ?? 0,
                });
            }

            db.Stories.Add(new Story
            {
                PageId = article.PageId,
                Language = Language,
                Text = written.Text,
                Model = written.Model.Length <= Story.ModelMaxLength
                    ? written.Model
                    : written.Model[..Story.ModelMaxLength],
            });

            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return written.Text;
            }
            catch (DbUpdateException) when (attempt == 1)
            {
                // A parallel request inserted the same place or story first (unique keys).
                db.ChangeTracker.Clear();
                if (await FindStoryAsync(db, article.PageId, cancellationToken) is { } existing)
                {
                    return existing.Text;
                }
                // Only the place collided: try once more, now that it exists.
            }
        }
    }

    // Built from the configured Wikipedia host, so it matches the language the page ids come from.
    private static string ArticleUrl(string apiBaseUrl, int pageId)
    {
        var api = new Uri(apiBaseUrl);
        return $"{api.Scheme}://{api.Authority}/?curid={pageId}";
    }
}
