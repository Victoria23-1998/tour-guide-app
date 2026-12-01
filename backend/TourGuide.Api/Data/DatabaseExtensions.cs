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

        services.AddDbContext<TourGuideDbContext>((provider, options) =>
            options.UseMySQL(provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.TourGuide));

        return services;
    }
}
