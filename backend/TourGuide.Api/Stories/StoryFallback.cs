namespace TourGuide.Api.Stories;

// When the AI can't write a story (no key, free quota used up, an error), the user hears the Wikipedia intro.
public static class StoryFallback
{
    // About a minute of speech: an intro can be several long paragraphs.
    public const int MaxLength = 1000;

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
}
