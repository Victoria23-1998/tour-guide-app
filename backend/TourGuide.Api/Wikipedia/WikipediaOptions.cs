using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Wikipedia;

public class WikipediaOptions
{
    public const string SectionName = "Wikipedia";

    // A Wikipedia language code ("en", "es", "pt-br"…). It becomes part of a host name, so only lowercase
    // letters and dashes are allowed, and it fits the Language columns (10 characters).
    private const string LanguagePattern = "^[a-z][a-z-]{1,9}$";

    // Places are found in this Wikipedia: English has the most articles with coordinates worldwide.
    [Required, RegularExpression(LanguagePattern)]
    public string SearchLanguage { get; set; } = "en";

    // Titles, articles and stories use this language. A place whose article doesn't exist in it keeps its
    // SearchLanguage title, and the AI still writes its story in this language.
    [Required, RegularExpression(LanguagePattern)]
    public string PreferredLanguage { get; set; } = "es";

    // Wikimedia requires a descriptive User-Agent with contact info.
    [Required]
    public string UserAgent { get; set; } = "TourGuideApp/0.1 (https://github.com/Victoria23-1998/tour-guide-app)";

    public static Uri ApiUrl(string language) => new($"https://{language}.wikipedia.org/w/api.php");

    // The link shown under a story. MediaWiki writes spaces as "_" and keeps "/" and ":" in its paths.
    public static string ArticleUrl(string language, string title)
    {
        var path = Uri.EscapeDataString(title.Replace(' ', '_')).Replace("%2F", "/").Replace("%3A", ":");
        return $"https://{language}.wikipedia.org/wiki/{path}";
    }
}
