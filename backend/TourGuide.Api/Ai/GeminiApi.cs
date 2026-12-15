using System.Net;
using System.Text.Json;

namespace TourGuide.Api.Ai;

// What every call to the Gemini API shares: the key header, one more try after a server error, logging and
// turning every failure into StoryWriterException (so the caller can fall back to something free).
public static class GeminiApi
{
    public const string BaseUrl = "https://generativelanguage.googleapis.com/v1beta/";

    public static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(1);

    // The key goes in a header, not in "?key=" like Google's examples, so it never appears in a logged URL.
    public static HttpRequestMessage Post(string path, HttpContent content, string apiKey)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, BaseUrl + path) { Content = content };
        request.Headers.Add("x-goog-api-key", apiKey);
        return request;
    }

    // Sends the request (made by newRequest, because HttpClient can't send one message twice) and reads the
    // successful answer with `read`. `what` names the call in logs ("story", "audio").
    public static async Task<T> SendAsync<T>(
        HttpClient httpClient,
        Func<HttpRequestMessage> newRequest,
        Func<HttpContent, CancellationToken, Task<T>> read,
        ILogger logger,
        string what,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await SendWithRetryAsync(httpClient, newRequest, logger, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                await LogFailureAsync(response, logger, what, cancellationToken);
                throw new StoryWriterException(response.StatusCode == HttpStatusCode.TooManyRequests
                    ? $"The {what} service is busy."
                    : $"The {what} service failed.");
            }

            return await read(response.Content, cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            logger.LogWarning(ex, "Could not reach the Gemini API ({What})", what);
            throw new StoryWriterException($"The {what} service is not reachable.", ex);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            // The HttpClient timeout (GeminiOptions) is reported as a cancellation.
            logger.LogWarning(ex, "The Gemini API did not answer in time ({What})", what);
            throw new StoryWriterException($"The {what} service timed out.", ex);
        }
        // NotSupportedException: the answer was not JSON (e.g. a proxy's page with an unsupported charset).
        catch (Exception ex) when (ex is JsonException or NotSupportedException or FormatException)
        {
            logger.LogError(ex, "Could not read the Gemini API response ({What})", what);
            throw new StoryWriterException($"The {what} service failed.", ex);
        }
    }

    // Gemini often answers 503 "high demand" for a moment, so a server error gets one more try after a short
    // pause. Not a 429: the free quota won't be back in a second, and another try would only use more of it.
    private static async Task<HttpResponseMessage> SendWithRetryAsync(
        HttpClient httpClient, Func<HttpRequestMessage> newRequest, ILogger logger, CancellationToken cancellationToken)
    {
        using (var first = newRequest())
        {
            var response = await httpClient.SendAsync(first, cancellationToken);
            if ((int)response.StatusCode < 500)
            {
                return response;
            }

            logger.LogWarning("Gemini API answered {StatusCode}, trying once more", (int)response.StatusCode);
            response.Dispose();
        }

        await Task.Delay(RetryDelay, cancellationToken);
        using var second = newRequest();
        return await httpClient.SendAsync(second, cancellationToken);
    }

    // Google's error body says why ("API_KEY_INVALID", "RESOURCE_EXHAUSTED"…). It never contains the key.
    private static async Task LogFailureAsync(
        HttpResponseMessage response, ILogger logger, string what, CancellationToken cancellationToken)
    {
        string? status = null, message = null;
        try
        {
            var error = await response.Content.ReadFromJsonAsync<ErrorResponse>(cancellationToken);
            (status, message) = (error?.Error?.Status, error?.Error?.Message);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            // Not JSON (e.g. a proxy's HTML page): the status code is enough.
        }

        var code = (int)response.StatusCode;
        if (response.StatusCode == HttpStatusCode.TooManyRequests || code >= 500)
        {
            // The free tier's per-minute or daily limit, or Google is overloaded: it will pass.
            logger.LogWarning("Gemini API answered {StatusCode} {Status} ({What}): {Message}", code, status, what, message);
        }
        else
        {
            // Usually a missing or wrong key, or a model id that doesn't exist: needs a fix.
            logger.LogError("Gemini API answered {StatusCode} {Status} ({What}): {Message}", code, status, what, message);
        }
    }

    private record ErrorResponse(ErrorDetail? Error);

    private record ErrorDetail(int Code, string? Message, string? Status);
}
