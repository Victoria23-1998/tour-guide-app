namespace TourGuide.Api.Audio;

public static class AudioExtensions
{
    public static IServiceCollection AddAudioEncoder(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AudioOptions>()
            .Bind(configuration.GetSection(AudioOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddSingleton<IAudioEncoder, LameMp3Encoder>();
        return services;
    }
}
