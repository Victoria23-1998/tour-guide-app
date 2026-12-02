using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Data;

// How long a request waits for the database. A frozen database (e.g. Docker Desktop crashed) accepts
// connections but never answers, so without a limit a request would hang for minutes.
public class DatabaseTimeoutOptions
{
    public const string SectionName = "Database";

    [Range(1, 60)]
    public int TimeoutSeconds { get; set; } = 5;

    public TimeSpan Timeout => TimeSpan.FromSeconds(TimeoutSeconds);
}
