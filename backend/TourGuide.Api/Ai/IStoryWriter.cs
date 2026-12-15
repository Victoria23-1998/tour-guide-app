using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Ai;

public interface IStoryWriter
{
    // Turns a Wikipedia intro (in any language) into a short narration in `language`, to be read aloud.
    // Throws StoryWriterException when the AI service is not configured, fails or declines.
    Task<WrittenStory> WriteAsync(WikipediaArticle article, string language, CancellationToken cancellationToken = default);
}

// Model: which AI model wrote the text, saved with the story.
public record WrittenStory(string Text, string Model);

public class StoryWriterException(string message, Exception? innerException = null)
    : Exception(message, innerException);
