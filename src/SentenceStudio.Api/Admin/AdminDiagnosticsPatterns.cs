using System.Text.RegularExpressions;

namespace SentenceStudio.Api.Admin;

/// <summary>
/// The shapes a string may have to leave the server in a diagnostics answer. A value of any other
/// shape is counted, never returned.
/// </summary>
/// <remarks>
/// <para>
/// Each pattern ends at <c>\z</c>, not <c>$</c>, which would also match before a final newline.
/// </para>
/// <para>
/// A device id, a change id or a row id is chosen by a client, and a schema object could be
/// created with any name. An agent with a shell reads these answers, so text in them must not be
/// able to say anything: each pattern admits ids, codes and names, and no spaces or punctuation
/// a sentence needs.
/// </para>
/// </remarks>
internal static partial class AdminDiagnosticsPatterns
{
    /// <summary>The longest lowercase hex id returned.</summary>
    public const int MaxHexLength = 64;

    /// <summary>A GUID as .NET writes it: lowercase, 8-4-4-4-12.</summary>
    public static bool IsGuid(string? value) => value is not null && GuidPattern().IsMatch(value);

    /// <summary>A client id: a canonical GUID, or lowercase hex of at most <see cref="MaxHexLength"/> characters.</summary>
    public static bool IsClientId(string? value) =>
        value is not null && (GuidPattern().IsMatch(value) || HexPattern().IsMatch(value));

    /// <summary>
    /// A schema, table, column, index, trigger or function name, or a fixed code: letters, digits
    /// and underscores, or EF's shortened form of a long name.
    /// </summary>
    public static bool IsName(string? value) => value is not null && NamePattern().IsMatch(value);

    /// <summary>An EF migration id: a 14-digit stamp, an underscore and a name.</summary>
    public static bool IsMigrationId(string? value) => value is not null && MigrationPattern().IsMatch(value);

    /// <summary>A column type as PostgreSQL prints it, such as <c>character varying(100)</c> or <c>text[]</c>.</summary>
    public static bool IsColumnType(string? value) => value is not null && ColumnTypePattern().IsMatch(value);

    /// <summary>A sync change kind, such as <c>vocabulary.attempt</c>.</summary>
    public static bool IsKind(string? value) => value is not null && KindPattern().IsMatch(value);

    /// <summary>A build's version without its commit, such as <c>1.0.0</c>.</summary>
    public static bool IsVersion(string? value) => value is not null && VersionPattern().IsMatch(value);

    /// <summary>A git commit: 40 lowercase hex characters.</summary>
    public static bool IsCommit(string? value) => value is not null && CommitPattern().IsMatch(value);

    /// <summary>A Container Apps revision name, such as <c>api--0000058</c>.</summary>
    public static bool IsRevision(string? value) => value is not null && RevisionPattern().IsMatch(value);

    [GeneratedRegex("^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex GuidPattern();

    [GeneratedRegex("^[0-9a-f]{1,64}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex HexPattern();

    // EF shortens a name longer than PostgreSQL's 63 characters to 62 and a tilde.
    [GeneratedRegex("^([A-Za-z0-9_]{1,63}|[A-Za-z0-9_]{62}~)\\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();

    [GeneratedRegex("^[0-9]{14}_[A-Za-z0-9_]{1,150}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex MigrationPattern();

    // A space only inside the built-in types whose names have one; any other type is one name.
    [GeneratedRegex(@"^(character varying|bit varying|double precision|[a-z_][a-z0-9_]{0,62})(\([0-9]{1,5}(,[0-9]{1,5})?\))?( with(out)? time zone)?(\[\])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ColumnTypePattern();

    [GeneratedRegex("^[a-z][a-z0-9_]{0,30}(\\.[a-z0-9_]{1,30}){0,2}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex KindPattern();

    [GeneratedRegex("^[0-9]{1,9}(\\.[0-9]{1,9}){1,3}(-[A-Za-z0-9.]{1,32})?\\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    [GeneratedRegex("^[0-9a-f]{40}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex CommitPattern();

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,62}\\z", RegexOptions.CultureInvariant)]
    private static partial Regex RevisionPattern();
}
