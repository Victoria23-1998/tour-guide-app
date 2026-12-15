using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;
using Microsoft.Extensions.Options;
using TourGuide.Api.Wikipedia;

namespace TourGuide.Api.Ai;

// Logs never name the page: a page id with a log timestamp would show where a user was and when.
public class ClaudeStoryWriter(
    AnthropicClient client, IOptions<AnthropicOptions> options, ILogger<ClaudeStoryWriter> logger) : IStoryWriter
{
    public async Task<WrittenStory> WriteAsync(
        WikipediaArticle article, string language, CancellationToken cancellationToken = default)
    {
        BetaMessage response;
        try
        {
            // Beta endpoint only for server-side fallback: if a safety classifier declines the request,
            // Anthropic re-serves it on a fallback model in the same call.
            response = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = options.Value.Model,
                MaxTokens = 4096,
                // A short retelling doesn't need deep reasoning, and the user is waiting.
                OutputConfig = new BetaOutputConfig { Effort = Effort.Low },
                Betas = ["server-side-fallback-2026-07-01"],
                // "default": Anthropic picks the fallback model by refusal category.
                Fallbacks = new Default(),
                System = StoryPrompt.System(language),
                Messages = [new BetaUserMessageParam { Content = StoryPrompt.Article(article) }],
            }, cancellationToken);
        }
        // Most specific first: each kind of failure gets its own log level and message.
        catch (AnthropicUnauthorizedException ex)
        {
            logger.LogError(ex, "The Anthropic API key is missing or invalid");
            throw new StoryWriterException("The story service is not configured.", ex);
        }
        catch (AnthropicRateLimitException ex)
        {
            logger.LogWarning(ex, "Anthropic rate limit reached");
            throw new StoryWriterException("The story service is busy.", ex);
        }
        catch (AnthropicApiException ex)
        {
            logger.LogError(ex, "Anthropic API request failed");
            throw new StoryWriterException("The story service failed.", ex);
        }
        catch (AnthropicException ex)
        {
            // Network errors (AnthropicIOException) and responses the SDK could not read.
            logger.LogWarning(ex, "Could not get an answer from the Anthropic API");
            throw new StoryWriterException("The story service is not reachable.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The SDK reports its own timeout (AnthropicOptions.TimeoutSeconds) as a cancellation.
            logger.LogWarning(ex, "The Anthropic API did not answer in time");
            throw new StoryWriterException("The story service timed out.", ex);
        }

        // Check why the model stopped before reading the text.
        if (response.StopReason != "end_turn")
        {
            logger.LogWarning("A story stopped with {StopReason}", response.StopReason);
            throw new StoryWriterException($"The story could not be written ({response.StopReason}).");
        }

        var text = string.Join(
            "\n",
            response.Content.Select(block => block.Value).OfType<BetaTextBlock>().Select(block => block.Text)).Trim();
        if (text.Length == 0)
        {
            throw new StoryWriterException("The story service returned no text.");
        }

        // The fallback may have answered, so save the model that actually wrote the story.
        return new WrittenStory(text, response.Model.Raw());
    }
}
