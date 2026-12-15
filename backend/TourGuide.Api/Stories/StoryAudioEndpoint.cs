using System.Globalization;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TourGuide.Api.Ai;
using TourGuide.Api.Data;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Stories;

// GET /api/places/{pageId}/story/audio: the saved story read aloud by an AI voice, as WAV.
// Logs never name the page: a page id with a log timestamp would show where a user was and when.
public static partial class StoryEndpoints
{
    public static string AudioPath(int pageId) =>
        string.Create(CultureInfo.InvariantCulture, $"/api/places/{pageId}/story/audio");

    private static async Task<IResult> GetStoryAudioAsync(
        int pageId,
        TourGuideDbContext db,
        IServiceScopeFactory scopes,
        ISpeechWriter speechWriter,
        IOptions<WikipediaOptions> wikipediaOptions,
        IOptions<DatabaseSettings> databaseSettings,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger(typeof(StoryEndpoints));
        var language = wikipediaOptions.Value.PreferredLanguage;
        var voice = speechWriter.Voice;
        var timeout = databaseSettings.Value.Timeout;

        // 1. Only a saved story gets audio: it was written by the AI for a place the app showed, so random
        // page ids can't spend the voice quota. Saved audio for this voice is served from the database.
        (int StoryId, string Text)? story;
        byte[]? savedWav;
        try
        {
            using var limit = Limit(timeout, cancellationToken);
            (story, savedWav) = await ReadAsync(limit.Token).WaitAsync(timeout, cancellationToken);
        }
        catch (Exception ex) when (ex is DbException or TimeoutException
                                   || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "Could not read story audio from the database");
            return Results.Problem(
                statusCode: StatusCodes.Status503ServiceUnavailable,
                title: "Audio is not available",
                detail: "Please try again in a moment.");
        }

        if (story is null)
        {
            return Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Story not found");
        }

        if (savedWav is not null)
        {
            return Results.File(savedWav, "audio/wav");
        }

        // 2. Record and save it. Not cancelled when the user stops listening or the phone stops waiting:
        // the voice quota is spent once Google starts, so the recording is kept for the next Listen.
        // (It is bounded by the HttpClient timeout and the database timeout instead.)
        var recording = RecordAsync(scopes, story.Value.StoryId, story.Value.Text, voice, speechWriter, timeout, logger);
        var wav = await recording.WaitAsync(cancellationToken);
        return wav is null
            ? Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The audio could not be made",
                detail: "The story will be read with the phone's voice.")
            : Results.File(wav, "audio/wav");

        async Task<((int, string)?, byte[]?)> ReadAsync(CancellationToken token)
        {
            var found = await db.Stories
                .AsNoTracking()
                .Where(s => s.PageId == pageId && s.Language == language)
                .Select(s => new { s.Id, s.Text })
                .FirstOrDefaultAsync(token);
            if (found is null)
            {
                return (null, null);
            }

            var wav = await FindAudioAsync(db, found.Id, voice, token);
            return ((found.Id, found.Text), wav);
        }
    }

    // Returns the WAV, or null when the voice failed (the writer logged why). Never throws for a voice or
    // database failure, so it can finish after the request is gone. It saves through its own scope, because the
    // request's DbContext is disposed when the request ends.
    private static async Task<byte[]?> RecordAsync(
        IServiceScopeFactory scopes,
        int storyId,
        string text,
        string voice,
        ISpeechWriter speechWriter,
        TimeSpan timeout,
        ILogger logger)
    {
        SpokenStory spoken;
        try
        {
            spoken = await speechWriter.SpeakAsync(text, CancellationToken.None);
        }
        catch (StoryWriterException)
        {
            return null;
        }

        // If saving fails, still give the user the audio we have.
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TourGuideDbContext>();
            using var limit = new CancellationTokenSource(timeout);
            return await SaveAudioAsync(db, storyId, voice, spoken, limit.Token).WaitAsync(timeout);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not save story audio");
            return spoken.Wav;
        }
    }

    private static Task<byte[]?> FindAudioAsync(
        TourGuideDbContext db, int storyId, string voice, CancellationToken cancellationToken) =>
        db.StoryAudios
            .AsNoTracking()
            .Where(a => a.StoryId == storyId && a.Voice == voice)
            .Select(a => a.Wav)
            .FirstOrDefaultAsync(cancellationToken);

    // Returns the saved audio: ours, or the one a parallel request saved first.
    private static async Task<byte[]> SaveAudioAsync(
        TourGuideDbContext db, int storyId, string voice, SpokenStory spoken, CancellationToken cancellationToken)
    {
        db.StoryAudios.Add(new StoryAudio
        {
            StoryId = storyId,
            Voice = voice,
            Model = DbText.Truncate(spoken.Model, StoryAudio.ModelMaxLength),
            Wav = spoken.Wav,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return spoken.Wav;
        }
        catch (DbUpdateException)
        {
            // The unique index on (StoryId, Voice): a parallel request saved its audio first.
            db.ChangeTracker.Clear();
            if (await FindAudioAsync(db, storyId, voice, cancellationToken) is { } existing)
            {
                return existing;
            }
            throw;
        }
    }
}
