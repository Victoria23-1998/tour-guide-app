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
    public static string AudioPath(int pageId) => $"/api/places/{pageId}/story/audio";

    private static async Task<IResult> GetStoryAudioAsync(
        int pageId,
        TourGuideDbContext db,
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

        // 2. Ask the AI voice. On a failure the phone reads the text with its own voice.
        SpokenStory spoken;
        try
        {
            spoken = await speechWriter.SpeakAsync(story.Value.Text, cancellationToken);
        }
        catch (StoryWriterException)
        {
            // The writer already logged the cause.
            return Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The audio could not be made",
                detail: "The story will be read with the phone's voice.");
        }

        // 3. Save it. If saving fails, still give the user the audio we have.
        try
        {
            using var limit = Limit(timeout, cancellationToken);
            var wav = await SaveAudioAsync(db, story.Value.StoryId, voice, spoken, limit.Token)
                .WaitAsync(timeout, cancellationToken);
            return Results.File(wav, "audio/wav");
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or OperationCanceledException
                                   && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not save story audio");
            return Results.File(spoken.Wav, "audio/wav");
        }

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
