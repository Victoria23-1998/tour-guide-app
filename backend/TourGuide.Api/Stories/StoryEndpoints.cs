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
public static partial class StoryEndpoints
{
    // Stories use the AI's quota (free, but limited per day) or money, so each client IP gets a limited
    // number per minute.
    public const string RateLimitPolicy = "stories";
    // Its own limit: every Listen asks for the story and then its audio, so one shared limit would halve both.
    public const string AudioRateLimitPolicy = "story-audio";
    public const int RequestsPerMinute = 20;

    public static IServiceCollection AddStoryRateLimiter(this IServiceCollection services) =>
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            foreach (var policy in new[] { RateLimitPolicy, AudioRateLimitPolicy })
            {
                options.AddPolicy(policy, context => RateLimitPartition.GetFixedWindowLimiter(
                    context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = RequestsPerMinute, Window = TimeSpan.FromMinutes(1) }));
            }
        });

    public static IEndpointRouteBuilder MapStoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/places/{pageId:int:min(1)}/story", GetStoryAsync)
            .WithName("GetPlaceStory")
            .RequireRateLimiting(RateLimitPolicy);
        app.MapGet("/api/places/{pageId:int:min(1)}/story/audio", GetStoryAudioAsync)
            .WithName("GetPlaceStoryAudio")
            .RequireRateLimiting(AudioRateLimitPolicy);
        return app;
    }

    // Language: the language of Text, so the phone picks a matching voice. It is the preferred language
    // (WikipediaOptions.PreferredLanguage) unless the AI failed and the place only has an article in another one.
    // AudioUrl: the story read aloud by an AI voice (GetStoryAudioAsync). Null for the Wikipedia fallback text,
    // which isn't saved: the phone reads that one with its own voice.
    public record StoryResponse(
        int PageId, string Title, string Text, string Language, string WikipediaUrl, string? AudioUrl);

    private static async Task<IResult> GetStoryAsync(
        int pageId,
        TourGuideDbContext db,
        IWikipediaClient wikipedia,
        IStoryWriter storyWriter,
        ISpeechWriter speechWriter,
        IOptions<WikipediaOptions> wikipediaOptions,
        IOptions<DatabaseSettings> databaseSettings,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(StoryEndpoints));
        // Stories are written in the preferred language, whatever the language of the article.
        var language = wikipediaOptions.Value.PreferredLanguage;
        // A frozen database accepts connections but never answers. Each database step gets a token that
        // cancels after the timeout (so the driver can cancel the command), and WaitAsync with the same
        // timeout, so we stop waiting even if the driver ignores the token.
        // (Checked with `docker compose pause mysql`: 503 after the timeout, and later requests work normally.)
        var timeout = databaseSettings.Value.Timeout;

        // 1. Cache first: each story is generated once. If the database is down we stop here,
        // because a story we can't save would use the AI again on every request.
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

        var articleUrl = WikipediaOptions.ArticleUrl(place.Language, place.Title);
        StoryResponse Response(string text, string textLanguage, bool saved) =>
            new(pageId, place.Title, text, textLanguage, articleUrl,
                saved && speechWriter.IsConfigured ? AudioPath(pageId) : null);

        // A story written with an older prompt is written again, so prompt changes reach saved stories too.
        if (saved is not null && saved.PromptVersion >= StoryPrompt.Version)
        {
            return Results.Ok(Response(saved.Text, language, saved: true));
        }

        // 2. Wikipedia article, in the language of the place's title (Spanish when it exists).
        WikipediaArticle? article;
        try
        {
            article = await wikipedia.GetArticleAsync(place.Language, place.Title, cancellationToken);
        }
        // TaskCanceledException is the HttpClient timeout, unless the caller cancelled the request.
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException
                                   && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not get a Wikipedia article");
            // A story from an older prompt can't be rewritten now, but it can still be told.
            return saved is not null
                ? Results.Ok(Response(saved.Text, language, saved: true))
                : Results.Problem(
                    statusCode: StatusCodes.Status502BadGateway,
                    title: "Wikipedia is not available",
                    detail: "Could not get this place's story right now. Please try again later.");
        }

        if (article is null)
        {
            return saved is not null
                ? Results.Ok(Response(saved.Text, language, saved: true))
                : Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Place not found");
        }

        // 3. Ask the AI. If it can't write the story, the user hears the Wikipedia intro instead (free).
        // It isn't saved, so a later request gets the AI's story once the AI works again.
        WrittenStory written;
        try
        {
            written = await storyWriter.WriteAsync(article, language, cancellationToken);
        }
        catch (StoryWriterException)
        {
            // The writer already logged the cause. A story from an older prompt still beats the raw Wikipedia text.
            return saved is not null
                ? Results.Ok(Response(saved.Text, language, saved: true))
                : Results.Ok(Response(StoryFallback.ForSpeech(article.Extract), article.Language, saved: false));
        }

        // 4. Save it (replacing an older one). If saving fails, still give the user the story we have.
        try
        {
            using var limit = Limit(timeout, cancellationToken);
            var text = await SaveStoryAsync(db, pageId, language, written, saved?.Id, limit.Token)
                .WaitAsync(timeout, cancellationToken);
            return Results.Ok(Response(text, language, saved: true));
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or OperationCanceledException
                                   && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not save a story");
            // Not saved, so there is no story for the audio endpoint to read.
            return Results.Ok(Response(written.Text, language, saved: false));
        }

        // Only places the app has shown (saved by /nearby) get a story. Otherwise anyone could
        // use up our AI quota by asking for stories of random Wikipedia page ids.
        async Task<(Place?, Story?)> ReadAsync(CancellationToken token)
        {
            var known = await db.Places.AsNoTracking().FirstOrDefaultAsync(p => p.PageId == pageId, token);
            return (known, known is null ? null : await FindStoryAsync(db, pageId, language, token));
        }
    }

    // A token that cancels after the timeout, or when the caller cancels the request.
    private static CancellationTokenSource Limit(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        return limit;
    }

    private static Task<Story?> FindStoryAsync(
        TourGuideDbContext db, int pageId, string language, CancellationToken cancellationToken) =>
        db.Stories
            .AsNoTracking()
            .FirstOrDefaultAsync(story => story.PageId == pageId && story.Language == language, cancellationToken);

    // Returns the saved text: ours, or the one a parallel request saved first.
    // olderStoryId: a story from an older prompt, replaced in place (same id) rather than added.
    private static async Task<string> SaveStoryAsync(
        TourGuideDbContext db,
        int pageId,
        string language,
        WrittenStory written,
        int? olderStoryId,
        CancellationToken cancellationToken)
    {
        var model = DbText.Truncate(written.Model, Story.ModelMaxLength);

        if (olderStoryId is { } id)
        {
            // The old story and its recordings are deleted, and ours is added with a new id. So a recording of the
            // old text that finishes later can't be saved for the new text: its story id no longer exists.
            // Deleted only if it is still old, so of two parallel rewrites, only the first one replaces it.
            int deleted;
            await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
            {
                await db.StoryAudios.Where(audio => audio.StoryId == id).ExecuteDeleteAsync(cancellationToken);
                deleted = await db.Stories
                    .Where(story => story.Id == id && story.PromptVersion < StoryPrompt.Version)
                    .ExecuteDeleteAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }

            if (deleted == 0
                && await FindStoryAsync(db, pageId, language, cancellationToken) is { } current
                && current.PromptVersion >= StoryPrompt.Version)
            {
                // A parallel request rewrote it first: return its story, like a parallel insert below.
                return current.Text;
            }
        }

        db.Stories.Add(new Story
        {
            PageId = pageId,
            Language = language,
            Text = written.Text,
            Model = model,
            PromptVersion = StoryPrompt.Version,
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
            if (await FindStoryAsync(db, pageId, language, cancellationToken) is { } existing)
            {
                return existing.Text;
            }
            throw;
        }
    }
}
