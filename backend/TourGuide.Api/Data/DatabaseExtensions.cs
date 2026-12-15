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

        services.AddOptions<DatabaseSettings>()
            .Bind(configuration.GetSection(DatabaseSettings.SectionName))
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
                            provider.GetRequiredService<IOptions<DatabaseSettings>>().Value.TimeoutSeconds);
                    }
                }));

        return services;
    }

    // Applies pending EF migrations when Database:MigrateOnStartup is true (see DatabaseSettings).
    public static void MigrateDatabaseIfConfigured(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<DatabaseSettings>>().Value.MigrateOnStartup)
        {
            return;
        }

        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<TourGuideDbContext>();
        // Not the short request timeout: a migration on a big table can take much longer.
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        db.Database.Migrate();
    }
}
