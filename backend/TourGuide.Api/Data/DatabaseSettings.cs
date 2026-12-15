using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Data;

// Section "Database" (the connection string itself is in DatabaseOptions / ConnectionStrings).
public class DatabaseSettings
{
    public const string SectionName = "Database";

    // How long a request waits for the database. A frozen database (e.g. Docker Desktop crashed) accepts
    // connections but never answers, so without a limit a request would hang for minutes.
    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 5;

    public TimeSpan Timeout => TimeSpan.FromSeconds(TimeoutSeconds);

    // Apply EF migrations when the app starts. Only set in compose.yaml for development, because
    // `dotnet ef database update` can't run on the dev machine (Windows Smart App Control).
    public bool MigrateOnStartup { get; set; }
}
