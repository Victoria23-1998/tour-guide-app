using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Ai;

// Used when Ai:Provider is "Gemini" (the default).
public class GeminiOptions
{
    public const string SectionName = "Gemini";

    // A free key from https://aistudio.google.com ("Get API key"). In development it comes from user-secrets,
    // never from appsettings.json: dotnet user-secrets set "Gemini:ApiKey" "..."
    // Without a key, stories use the Wikipedia text.
    public string? ApiKey { get; set; }

    // Part of the request path, so only the characters of model ids are allowed.
    [Required, RegularExpression("^[a-z0-9][a-z0-9.-]*$")]
    public string Model { get; set; } = "gemini-3.5-flash-lite";

    // Each try waits at most this long. A server error (503 "high demand") gets one more try; any other
    // failure gives the user the Wikipedia text.
    [Range(5, 120)]
    public int TimeoutSeconds { get; set; } = 30;

    // Text-to-speech: reads saved stories aloud (StoryAudio). Same key and same character rules as Model.
    [Required, RegularExpression("^[a-z0-9][a-z0-9.-]*$")]
    public string SpeechModel { get; set; } = "gemini-3.8-flash-tts";

    // One of Gemini's prebuilt voices ("Charon -- Informative"). Audio is saved per voice, so a new voice
    // gets new audio.
    [Required, RegularExpression("^[A-Za-z]{1,50}$")]
    public string Voice { get; set; } = "Charon";

    // How the voice should sound. Sent apart from the text, so it is never read aloud.
    [Required, MaxLength(300)]
    public string SpeechStyle { get; set; } =
        "serious, calm and informative, like the narrator of a museum audio guide; steady pace; not theatrical";

    // Audio takes longer than text (about 10 s for 30 s of speech). Per try: a 5xx gets one more try.
    // The phone stops waiting after 60 s and uses its own voice; the recording is still saved for next time.
    [Range(10, 300)]
    public int SpeechTimeoutSeconds { get; set; } = 45;
}
