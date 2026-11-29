namespace SentenceStudio.Native;

/// <summary>
/// A stored vocabulary term as a screen shows it (issue 356). A term can be stored with
/// white space around it (a line break after it, a space before it), and SwiftUI draws
/// that white space where the web page collapses it: issue 328 showed a quiz answer one
/// text line taller than the others. Use this only for text that is shown. A value that
/// is matched against storage, graded or saved keeps the term as stored.
/// </summary>
internal static class NativeShownTerm
{
    public static string Of(string? stored) => stored?.Trim() ?? string.Empty;
}
