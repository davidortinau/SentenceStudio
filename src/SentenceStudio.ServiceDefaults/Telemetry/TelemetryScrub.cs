using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SentenceStudio.Telemetry;

/// <summary>
/// What of a log line may leave the device (issue 545). The file log keeps every line whole,
/// on the phone; a line sent to Application Insights must not carry a row of the learner's
/// data, an email address or a profile id. The native apps apply it in their own log
/// provider and the MAUI apps through <see cref="TelemetryScrubLogProcessor"/> (issue 631),
/// which is why it lives in the one project every sender references.
/// </summary>
/// <remarks>
/// The rule is by construction, not a list of known lines: about a thousand Warning-or-above
/// templates can run in the app, and libraries add their own. A line goes out as its
/// <em>template</em>, with a placeholder's value filled in only when the value cannot be
/// learner content: a number, a boolean, an enum, a time, or text under a placeholder name
/// that only ever holds one of the app's own words (<see cref="SafeTextNames"/>). Any other
/// text or object is replaced by <see cref="Withheld"/>. What is left is then searched for
/// email addresses and ids.
/// </remarks>
public static partial class TelemetryScrub
{
    public const string Withheld = "[withheld]";
    public const string Email = "[email]";
    public const string Id = "[id]";
    public const string NoTemplate = "[A line with no template: its text is only in the app's log file.]";

    /// <summary>
    /// Placeholder names whose text is one of the app's own words (a screen, a phase, a
    /// table, an outcome), never something the learner wrote or an identity.
    /// </summary>
    public static readonly IReadOnlySet<string> SafeTextNames = new HashSet<string>(StringComparer.Ordinal)
    {
        "Destination", "Tab", "StudyPhase", "ScenePhase", "Phase", "Status", "FailureType",
        "Table", "Column", "Operation", "OperationName", "ActivityType", "Outcome",
        "MigrationId", "Culture", "Language", "LanguageCode", "Code", "Type", "ContentType",
        "ResponseType", "Tier",
    };

    /// <summary>
    /// The sync library's own fixed phrases. Its message arrives as one text with the row it
    /// is about, so only the phrase goes out: "Skip conflict" and not what was skipped.
    /// </summary>
    public static readonly string[] KnownPhrases =
    [
        "Skip conflict",
        "Force write on conflict occurred",
        "Insert on delete conflict occurred",
        "No row affected on insert",
    ];

    [GeneratedRegex(@"[A-Za-z0-9._%+\-]+@[A-Za-z0-9\-]+(?:\.[A-Za-z0-9\-]+)+")]
    private static partial Regex EmailPattern();

    [GeneratedRegex(@"(?<![0-9A-Fa-f])(?:[0-9A-Fa-f]{8}-(?:[0-9A-Fa-f]{4}-){3}[0-9A-Fa-f]{12}|[0-9A-Fa-f]{32})(?![0-9A-Fa-f])")]
    private static partial Regex IdPattern();

    // {Name}, {@Name}, {Name,10}, {Name:F0}; "{{" and "}}" are literal braces.
    [GeneratedRegex(@"\{\{|\}\}|\{[@$]?(?<name>[^{}:,]+)(?:,[^{}:]*)?(?::(?<format>[^{}]*))?\}")]
    private static partial Regex Placeholder();

    /// <summary>Email addresses and ids (a profile id is one) taken out of a text.</summary>
    public static string Text(string text) =>
        IdPattern().Replace(EmailPattern().Replace(text, Email), Id);

    public static bool HasIdentity(string text) =>
        EmailPattern().IsMatch(text) || IdPattern().IsMatch(text);

    /// <summary>
    /// The line as it may be sent: the template with the values that are safe, and those
    /// values by name. A state with no template gives <see cref="NoTemplate"/>.
    /// </summary>
    public static (string Message, IReadOnlyList<KeyValuePair<string, string>> Values) Line(object? state)
    {
        if (state is not IReadOnlyList<KeyValuePair<string, object?>> pairs)
            return (NoTemplate, []);
        string? template = null;
        var given = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var pair in pairs)
        {
            if (pair.Key == "{OriginalFormat}")
                template = pair.Value as string;
            else
                given[pair.Key.TrimStart('@', '$')] = pair.Value;
        }
        if (template is null)
            return (NoTemplate, []);

        var values = new List<KeyValuePair<string, string>>(given.Count);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var message = Placeholder().Replace(template, match =>
        {
            if (match.Value is "{{")
                return "{";
            if (match.Value is "}}")
                return "}";
            var name = match.Groups["name"].Value.Trim();
            if (!given.TryGetValue(name, out var value))
                return Withheld;
            var format = match.Groups["format"].Success ? match.Groups["format"].Value : null;
            var text = Value(name, value, format);
            if (seen.Add(name))
                values.Add(new(name, text));
            return text;
        });
        return (Text(message), values);
    }

    public static string Value(string name, object? value, string? format = null) => value switch
    {
        null => "(null)",
        bool flag => flag ? "True" : "False",
        Enum word => word.ToString(),
        sbyte or byte or short or ushort or int or uint or long or ulong or float or double or decimal
            or DateTime or DateTimeOffset or TimeSpan or DateOnly or TimeOnly
            => ((IFormattable)value).ToString(format, CultureInfo.InvariantCulture),
        string text when SafeTextNames.Contains(name) => Text(text),
        string text => Phrase(text),
        _ => Withheld,
    };

    private static string Phrase(string text)
    {
        foreach (var phrase in KnownPhrases)
            if (text.Contains(phrase, StringComparison.Ordinal))
                return $"{phrase} {Withheld}";
        return Withheld;
    }

    /// <summary>
    /// An exception goes out whole (type, message, stack) unless its text holds an email or
    /// an id. Then it cannot go as an exception, whose message the exporter reads itself: its
    /// text is sent with those taken out, under the line's message.
    /// </summary>
    public static string? ExceptionAsText(Exception? exception)
    {
        if (exception is null)
            return null;
        var text = exception.ToString();
        return HasIdentity(text)
            ? new StringBuilder(exception.GetType().FullName).Append(": ").Append(Text(text)).ToString()
            : null;
    }
}
