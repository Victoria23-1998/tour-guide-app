namespace TourGuide.Api.Audio;

public interface IAudioEncoder
{
    // Compresses a WAV recording. Never fails because of the encoder: then it returns the WAV as it is,
    // so a story always has audio.
    Task<EncodedAudio> EncodeAsync(byte[] wav, CancellationToken cancellationToken = default);
}

// ContentType: "audio/mpeg" or, when the encoder failed, "audio/wav".
public record EncodedAudio(byte[] Data, string ContentType);
