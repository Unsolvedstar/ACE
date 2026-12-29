using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc;

namespace AcmeHR.Api.Common;

/// <summary>
/// Says in plain words which field of a request can't be read, such as a date that isn't one. People get to
/// see this, and the framework's own text is about data types and byte positions.
/// </summary>
public static partial class UnreadableRequest
{
    public static IActionResult ToResponse(ActionContext context)
    {
        // Such a field is listed by its path within the request, as in "$.dueDate" or "$.items[2].score". What
        // else is listed then only follows from it.
        var unreadable = context.ModelState
            .Where(entry => entry.Key.StartsWith('$') && entry.Value!.Errors.Count > 0)
            .ToDictionary(entry => entry.Key, entry => new[] { Describe(entry.Key) });

        return new BadRequestObjectResult(
            unreadable.Count > 0 ? new ValidationProblemDetails(unreadable) : new ValidationProblemDetails(context.ModelState));
    }

    private static string Describe(string path)
    {
        var field = path[(path.LastIndexOf('.') + 1)..];
        if (field.StartsWith('$'))
        {
            return "The request could not be read.";
        }

        var words = StartOfNextWord().Replace(Suffix().Replace(field, string.Empty), " ").ToLowerInvariant();
        return $"Please check the {words}: it isn't filled in correctly.";
    }

    [GeneratedRegex("(AtUtc|Utc|Id|Ids)?(\\[\\d+\\])?$")]
    private static partial Regex Suffix();

    [GeneratedRegex("(?<=[a-z0-9])(?=[A-Z])")]
    private static partial Regex StartOfNextWord();
}
