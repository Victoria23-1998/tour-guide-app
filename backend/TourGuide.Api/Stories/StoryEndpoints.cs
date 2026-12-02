using System.Data.Common;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TourGuide.Api.Ai;
using TourGuide.Api.Data;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Stories;

// Logs never name the page: a page id with a log timestamp would show where a user was and when.
public static class StoryEndpoints
{
    // The MVP is English only (see README "Out of scope").
    public const string Language = "en";

    // Stories cost money, so each client IP gets a limited number per minute.
    public const string RateLimitPolicy = "stories";
    public const int RequestsPerMinute = 20;

    public static IServiceCollection AddStoryRateLimiter(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(RateLimitPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                _ => new FixedWindowRateLimiterOptions { PermitLimit = RequestsPerMinute, Window = TimeSpan.FromMinutes(1) }));
        });

    public static IEndpointRouteBuilder MapStoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/places/{pageId:int:min(1)}/story", GetStoryAsync)
            .WithName("GetPlaceStory")
            .RequireRateLimiting(RateLimitPolicy);
        return app;
    }

    public record StoryResponse(int PageId, string Title, string Text, string WikipediaUrl);

    private static async Task<IResult> GetStoryAsync(
        int pageId,
        TourGuideDbContext db,
        IWikipediaClient wikipedia,
        IStoryWriter storyWriter,
        IOptions<WikipediaOptions> wikipediaOptions,
        IOptions<DatabaseSettings> databaseSettings,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(StoryEndpoints));
        var articleUrl = ArticleUrl(wikipediaOptions.Value.BaseUrl, pageId);
        // A frozen database accepts connections but never answers. Each database step gets a token that
        // cancels after the timeout (so the driver can cancel the command), and WaitAsync with the same
        // timeout, so we stop waiting even if the driver ignores the token.
        // (Checked with `docker compose pause mysql`: 503 after the timeout, and later requests work normally.)
        var timeout = databaseSettings.Value.Timeout;

        // 1. Cache first: each story is generated once. If the database is down we stop here,
        // because a story we can't save would be paid for again on every request.
        Place? place;
        Story? saved;
        try
        {
            using var limit = Limit(timeout, cancellationToken);
            (place, saved) = await ReadAsync(limit.Token).WaitAsync(timeout, cancellationToken);
        }
        catch (Exception ex) when (ex is DbException or TimeoutException
                                   || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not read stories from the database");
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Stories are not available",
                detail: "Please try again in a moment.");
        }

        if (place is null)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Place not found");
        }

        if (saved is not null)
        {
            return Results.Ok(new StoryResponse(pageId, place.Title, saved.Text, articleUrl));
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
            logger.LogError(ex, "Could not get a Wikipedia article");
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
            using var limit = Limit(timeout, cancellationToken);
            var text = await SaveStoryAsync(db, pageId, written, limit.Token).WaitAsync(timeout, cancellationToken);
            return Results.Ok(new StoryResponse(pageId, place.Title, text, articleUrl));
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or OperationCanceledException
                                   && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not save a story");
            return Results.Ok(new StoryResponse(pageId, place.Title, written.Text, articleUrl));
        }

        // Only places the app has shown (saved by /nearby) get a story. Otherwise anyone could
        // spend our AI budget by asking for stories of random Wikipedia page ids.
        async Task<(Place?, Story?)> ReadAsync(CancellationToken token)
        {
            var known = await db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.PageId == pageId, token);
            return (known, known is null ? null : await FindStoryAsync(db, pageId, token));
        }
    }

    // A token that cancels after the timeout, or when the caller cancels the request.
    private static CancellationTokenSource Limit(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        return limit;
    }

    private static Task<Story?> FindStoryAsync(TourGuideDbContext db, int pageId, CancellationToken cancellationToken) =>
        db.Stories
            .AsNoTracking()
            .FirstOrDefaultAsync(story => story.PageId == pageId && story.Language == Language, cancellationToken);

    // Returns the saved text: ours, or the one a parallel request saved first.
    private static async Task<string> SaveStoryAsync(
        TourGuideDbContext db, int pageId, WrittenStory written, CancellationToken cancellationToken)
    {
        db.Stories.Add(new Story
        {
            PageId = pageId,
            Language = Language,
            Text = written.Text,
            Model = DbText.Truncate(written.Model, Story.ModelMaxLength),
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return written.Text;
        }
        catch (DbUpdateException)
        {
            // The unique index on (PageId, Language): a parallel request saved its story first.
            db.ChangeTracker.Clear();
            if (await FindStoryAsync(db, pageId, cancellationToken) is { } existing)
            {
                return existing.Text;
            }
            throw;
        }
    }

    // Built from the configured Wikipedia host, so it matches the language the page ids come from.
    private static string ArticleUrl(string apiBaseUrl, int pageId)
    {
        var api = new Uri(apiBaseUrl);
        return $"{api.Scheme}://{api.Authority}/?curid={pageId}";
    }
}
