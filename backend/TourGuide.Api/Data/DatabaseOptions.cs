using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Data;

// Bound to the "ConnectionStrings" section, so the value is ConnectionStrings:TourGuide.
public class DatabaseOptions
{
    public const string SectionName = "ConnectionStrings";

    // Never in appsettings.json. In development, compose.yaml sets the environment variable
    // ConnectionStrings__TourGuide (server=mysql;...) from the password in .env.
    [Required(ErrorMessage = "ConnectionStrings:TourGuide is missing. In development, start the API with `docker compose up` (compose.yaml sets it from .env).")]
    public string TourGuide { get; set; } = "";
}
