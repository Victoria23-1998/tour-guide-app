using System.Data.Common;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using TourGuide.Api.Ai;
using TourGuide.Api.Audio;
using TourGuide.Api.Data;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Stories;

// GET /api/places/{pageId}/story/audio: the saved story read aloud by an AI voice, as MP3 (WAV if the
// conversion failed).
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
        IAudioEncoder encoder,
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
        EncodedAudio? saved;
        try
        {
            using var limit = Limit(timeout, cancellationToken);
            (story, saved) = await ReadAsync(limit.Token).WaitAsync(timeout, cancellationToken);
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

        if (saved is not null)
        {
            // A WAV is saved when LAME failed (maybe only for a moment), or it is from before MP3: try again,
            // so it doesn't stay about 6 times bigger for good.
            if (saved.ContentType == LameMp3Encoder.Wav)
            {
                saved = await ConvertSavedWavAsync(
                    db, story.Value.StoryId, voice, saved, encoder, timeout, logger, cancellationToken);
            }
            return Results.File(saved.Data, saved.ContentType);
        }

        // 2. Record, compress and save it. Not cancelled when the user stops listening or the phone stops
        // waiting: the voice quota is spent once Google starts, so the recording is kept for the next Listen.
        // (It is bounded by the HttpClient, encoder and database timeouts instead.)
        var recording = RecordAsync(
            scopes, story.Value.StoryId, story.Value.Text, voice, speechWriter, encoder, timeout, logger);
        var audio = await recording.WaitAsync(cancellationToken);
        return audio is null
            ? Results.Problem(
                statusCode: StatusCodes.Status502BadGateway,
                title: "The audio could not be made",
                detail: "The story will be read with the phone's voice.")
            : Results.File(audio.Data, audio.ContentType);

        async Task<((int, string)?, EncodedAudio?)> ReadAsync(CancellationToken token)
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

            var audio = await FindAudioAsync(db, found.Id, voice, token);
            return ((found.Id, found.Text), audio);
        }
    }

    // Returns the audio, or null when the voice failed (the writer logged why). Never throws for a voice, encoder
    // or database failure, so it can finish after the request is gone. It saves through its own scope, because
    // the request's DbContext is disposed when the request ends.
    private static async Task<EncodedAudio?> RecordAsync(
        IServiceScopeFactory scopes,
        int storyId,
        string text,
        string voice,
        ISpeechWriter speechWriter,
        IAudioEncoder encoder,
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

        // MP3 is about 6 times smaller than the WAV Google sends. On a failure the WAV is kept (and converted on
        // a later Listen), so the paid-for recording is never lost.
        EncodedAudio audio;
        try
        {
            audio = await encoder.EncodeAsync(spoken.Wav, CancellationToken.None);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Could not convert story audio to MP3, so it is kept as WAV");
            audio = new EncodedAudio(spoken.Wav, LameMp3Encoder.Wav);
        }

        // If saving fails, still give the user the audio we have.
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<TourGuideDbContext>();
            using var limit = new CancellationTokenSource(timeout);
            return await SaveAudioAsync(db, storyId, voice, spoken.Model, audio, limit.Token).WaitAsync(timeout);
        }
        catch (Exception ex) when (ex is DbException or DbUpdateException or TimeoutException or OperationCanceledException)
        {
            logger.LogWarning(ex, "Could not save story audio");
            return audio;
        }
    }

    // Converts a saved WAV to MP3 and saves the MP3 in its place. Best effort: on any failure the WAV is served.
    private static async Task<EncodedAudio> ConvertSavedWavAsync(
        TourGuideDbContext db,
        int storyId,
        string voice,
        EncodedAudio wav,
        IAudioEncoder encoder,
        TimeSpan timeout,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        EncodedAudio converted;
        try
        {
            converted = await encoder.EncodeAsync(wav.Data, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not convert saved story audio to MP3");
            return wav;
        }

        if (converted.ContentType == LameMp3Encoder.Wav)
        {
            return wav; // The encoder logged why.
        }

        try
        {
            using var limit = Limit(timeout, cancellationToken);
            await db.StoryAudios
                .Where(a => a.StoryId == storyId && a.Voice == voice && a.ContentType == LameMp3Encoder.Wav)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(a => a.Data, converted.Data)
                    .SetProperty(a => a.ContentType, converted.ContentType), limit.Token)
                .WaitAsync(timeout, cancellationToken);
        }
        catch (Exception ex) when (ex is DbException or TimeoutException
                                   || ex is OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Could not save the MP3 of a story's audio");
        }
        return converted;
    }

    private static Task<EncodedAudio?> FindAudioAsync(
        TourGuideDbContext db, int storyId, string voice, CancellationToken cancellationToken) =>
        db.StoryAudios
            .AsNoTracking()
            .Where(a => a.StoryId == storyId && a.Voice == voice)
            .Select(a => new EncodedAudio(a.Data, a.ContentType))
            .FirstOrDefaultAsync(cancellationToken);

    // Returns the saved audio: ours, or the one a parallel request saved first.
    private static async Task<EncodedAudio> SaveAudioAsync(
        TourGuideDbContext db,
        int storyId,
        string voice,
        string model,
        EncodedAudio audio,
        CancellationToken cancellationToken)
    {
        db.StoryAudios.Add(new StoryAudio
        {
            StoryId = storyId,
            Voice = voice,
            Model = DbText.Truncate(model, StoryAudio.ModelMaxLength),
            Data = audio.Data,
            ContentType = audio.ContentType,
        });

        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return audio;
        }
        catch (DbUpdateException)
        {
            // The unique index on (StoryId, Voice): a parallel request saved its audio first.
            // (Or the story was replaced by a newer prompt meanwhile: its id is gone, nothing is saved.)
            db.ChangeTracker.Clear();
            if (await FindAudioAsync(db, storyId, voice, cancellationToken) is { } existing)
            {
                return existing;
            }
            throw;
        }
    }
}
