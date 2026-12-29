using System.Text.RegularExpressions;
using AcmeHR.Domain.Enums;

namespace AcmeHR.Infrastructure.Common;

/// <summary>Helpers for text that people get to read, in notifications and documents.</summary>
internal static partial class DisplayText
{
    /// <summary>The name of an enum value in words: FamilyResponsibility is "Family Responsibility".</summary>
    public static string ToWords(this Enum value) =>
        value is BoardTaskStatus.Todo ? "To Do" : StartOfNextWord().Replace(value.ToString(), " ");

    /// <summary>Cuts off a text that is longer than its column in the database can hold.</summary>
    public static string Shorten(this string text, int maxLength)
    {
        if (text.Length <= maxLength)
        {
            return text;
        }

        // Never cut an emoji or other two-part character in half: the database would refuse the text.
        var end = maxLength - 1;
        return text[..(char.IsHighSurrogate(text[end - 1]) ? end - 1 : end)] + "…";
    }

    [GeneratedRegex("(?<=[a-z])(?=[A-Z])")]
    private static partial Regex StartOfNextWord();
}
