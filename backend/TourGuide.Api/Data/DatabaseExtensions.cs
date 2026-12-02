using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace TourGuide.Api.Data;

public static class DatabaseExtensions
{
    public static IServiceCollection AddTourGuideDatabase(
        this IServiceCollection services, IConfiguration configuration)
    {
        // ValidateOnStart: a missing connection string stops the app at startup, not on the first request.
        services.AddOptions<DatabaseOptions>()
            .Bind(configuration.GetSection(DatabaseOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<DatabaseTimeoutOptions>()
            .Bind(configuration.GetSection(DatabaseTimeoutOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddDbContext<TourGuideDbContext>((provider, options) =>
            options.UseMySQL(
                provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.TourGuide,
                mysql =>
                {
                    // At run time the driver gives up on a command after this long too. Not for
                    // `dotnet ef` (migrations): an index on a big table can take much longer.
                    if (!EF.IsDesignTime)
                    {
                        mysql.CommandTimeout(
                            provider.GetRequiredService<IOptions<DatabaseTimeoutOptions>>().Value.TimeoutSeconds);
                    }
                }));

        return services;
    }
}
