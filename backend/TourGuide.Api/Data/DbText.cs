namespace TourGuide.Api.Data;

public static class DbText
{
    // Cuts a value to a column's max length without splitting an emoji (a UTF-16 surrogate pair) in half.
    public static string Truncate(string value, int maxLength)
    {
        if (value.Length <= maxLength)
        {
            return value;
        }

        var length = char.IsHighSurrogate(value[maxLength - 1]) ? maxLength - 1 : maxLength;
        return value[..length];
    }
}
