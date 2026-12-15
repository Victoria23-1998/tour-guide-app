using System.Text.RegularExpressions;

namespace TourGuide.Api.Stories;

// When the AI can't write a story (no key, free quota used up, an error), the user hears the Wikipedia intro.
public static partial class StoryFallback
{
    // About a minute of speech: an intro can be several long paragraphs.
    public const int MaxLength = 1000;

    // Prepares a Wikipedia intro to be read aloud: without asides, at most maxLength characters.
    // Wikipedia leaves zero-width spaces where footnotes were ("España​y"), which a voice could read as one
    // word, so they become spaces. (No-break spaces stay: "3 506 730" is one number.)
    public static string ForSpeech(string text, int maxLength = MaxLength) =>
        Shorten(Spaces().Replace(RemoveAsides(text.Replace('​', ' ')), " "), maxLength);

    // Removes "(…)" and "[…]": intros often start with a pronunciation guide, like
    // "Madrid (pronunciación en AFI: [maˈðɾið])", which text-to-speech would read symbol by symbol.
    public static string RemoveAsides(string text)
    {
        // Innermost first, so "( … [ … ] … )" goes in two rounds. A few rounds cover real nesting.
        for (var round = 0; round < 3; round++)
        {
            var cleaned = Aside().Replace(text, "");
            if (cleaned == text)
            {
                break;
            }
            text = cleaned;
        }
        // "Madrid (…), capital" leaves "Madrid , capital".
        return SpaceBeforePunctuation().Replace(text, "$1");
    }

    // Cuts a long text after the last sentence that fits, or at the last space if no sentence ends early enough.
    public static string Shorten(string text, int maxLength = MaxLength)
    {
        text = text.Trim();
        if (text.Length <= maxLength)
        {
            return text;
        }

        // A sentence ends at punctuation followed by a space, so "1.5 km" is not an end. Only cut there if it keeps
        // a fair part of the text: "St. Paul's" near the start would otherwise leave a few words.
        for (var i = maxLength - 1; i >= maxLength / 3; i--)
        {
            if (text[i] is '.' or '!' or '?' && char.IsWhiteSpace(text[i + 1]))
            {
                return text[..(i + 1)];
            }
        }

        var head = text[..maxLength];
        var space = head.LastIndexOf(' ');
        return (space > 0 ? head[..space] : head).TrimEnd() + "…";
    }

    [GeneratedRegex(@"[ \t]*[\(\[][^\(\)\[\]]*[\)\]]")]
    private static partial Regex Aside();

    [GeneratedRegex(@"[ \t]+([,.;:!?])")]
    private static partial Regex SpaceBeforePunctuation();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex Spaces();
}
