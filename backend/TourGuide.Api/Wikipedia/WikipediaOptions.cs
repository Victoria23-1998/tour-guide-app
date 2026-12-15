using System.ComponentModel.DataAnnotations;

namespace TourGuide.Api.Wikipedia;

public class WikipediaOptions
{
    public const string SectionName = "Wikipedia";

    // A Wikipedia language code ("en", "es", "be-tarask"…). It becomes part of a host name, so it must be
    // letter groups joined by single dashes, and it must fit the Language columns (10 characters).
    private const string LanguagePattern = "^[a-z]{2,3}(-[a-z]+)*$";
    private const int LanguageMaxLength = 10;

    // Places are found in this Wikipedia: English has the most articles with coordinates worldwide.
    [Required, RegularExpression(LanguagePattern), MaxLength(LanguageMaxLength)]
    public string SearchLanguage { get; set; } = "en";

    // Titles, articles and stories use this language. A place whose article doesn't exist in it keeps its
    // SearchLanguage title, and the AI still writes its story in this language.
    [Required, RegularExpression(LanguagePattern), MaxLength(LanguageMaxLength)]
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
