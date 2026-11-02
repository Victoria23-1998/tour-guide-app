using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Data;

// Bound to the "ConnectionStrings" section, so the value is ConnectionStrings:TourGuide.
public class DatabaseOptions
{
    public const string SectionName = "ConnectionStrings";

    // In development this comes from user-secrets, never from appsettings.json:
    // dotnet user-secrets set "ConnectionStrings:TourGuide" "server=localhost;port=3306;database=tourguide;user=tourguide;password=...;Connect Timeout=5"
    [Required(ErrorMessage = "ConnectionStrings:TourGuide is missing. Set it with dotnet user-secrets (see README).")]
    public string TourGuide { get; set; } = "";
}
