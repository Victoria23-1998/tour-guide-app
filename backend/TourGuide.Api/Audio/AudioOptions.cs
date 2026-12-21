using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Audio;

// How story recordings are compressed before they are saved and sent to the phone.
public class AudioOptions
{
    public const string SectionName = "Audio";

    // The LAME MP3 encoder (the `lame` package in the API's Docker image).
    [Required]
    public string LamePath { get; set; } = "lame";

    // Constant bitrate in kbps for mono speech: 48 sounds like the WAV and is about 6 times smaller.
    [Range(32, 128)]
    public int Mp3Bitrate { get; set; } = 48;

    [Range(5, 120)]
    public int EncodeTimeoutSeconds { get; set; } = 30;
}
