namespace SentenceStudio.Shared.Models;

/// <summary>
/// Reads one line of delimited text (comma, tab, pipe) the way a spreadsheet writes it.
/// Shared by the vocabulary paste and the content import so both split a line alike (issue 609).
/// </summary>
public static class DelimitedLine
{
    /// <summary>
    /// Splits a line on the delimiter. A field that opens with a double quote (after any
    /// whitespace) runs to its closing quote, a doubled quote inside it does not close it, and a
    /// delimiter inside it does not split the line. A quote anywhere else is only a character.
    /// The quotes stay in the parts; <see cref="Unquote"/> takes them off.
    /// </summary>
    public static string[] Split(string line, char delimiter)
    {
        var parts = new List<string>();
        var start = 0;
        while (true)
        {
            var i = start;
            while (i < line.Length && line[i] != delimiter && char.IsWhiteSpace(line[i]))
                i++;
            if (i < line.Length && line[i] == '"')
            {
                i++;
                while (i < line.Length)
                {
                    if (line[i] != '"')
                        i++;
                    else if (i + 1 < line.Length && line[i + 1] == '"')
                        i += 2;
                    else
                        break;
                }
            }

            var end = i < line.Length ? line.IndexOf(delimiter, i) : -1;
            if (end < 0)
            {
                parts.Add(line[start..]);
                return parts.ToArray();
            }

            parts.Add(line[start..end]);
            start = end + 1;
        }
    }

    /// <summary>How many delimiters of the line separate fields, with quoted ones not counted.</summary>
    public static int CountDelimiters(string line, char delimiter) => Split(line, delimiter).Length - 1;

    /// <summary>
    /// A field that opens with a quote loses its surrounding quotes and reads a doubled quote
    /// inside as one; any other field is returned as it is.
    /// </summary>
    public static string Unquote(string field)
    {
        var trimmed = field.Trim();
        if (trimmed.Length == 0 || trimmed[0] != '"')
            return field;
        var inner = trimmed.Length > 1 && trimmed[^1] == '"' ? trimmed[1..^1] : trimmed[1..];
        return inner.Replace("\"\"", "\"");
    }
}
