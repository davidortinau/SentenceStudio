using System.Collections.Immutable;
using System.Globalization;
using System.Text;

namespace SentenceStudio.Services.DailyReview;

/// <summary>One place in a row: its syllable (or letter), empty where the other row has one more, and whether the rows differ here.</summary>
public sealed record AnswerCell(string Text, bool Differs);

/// <summary>
/// What the learner typed beside the right answer, place by place: both rows have the same number
/// of cells, lined up by the fewest changes. A place is a syllable in Korean, a letter elsewhere.
/// </summary>
public sealed record AnswerComparison(ImmutableArray<AnswerCell> Wrote, ImmutableArray<AnswerCell> Correct)
{
    /// <summary>The longest word that is shown in squares; a longer one is a line of text.</summary>
    public const int MostSquares = 6;

    public int Differences => Correct.Count(cell => cell.Differs);

    /// <summary>Whether both rows can be shown in squares.</summary>
    public bool FitsSquares => Wrote.Length <= MostSquares && Wrote.Concat(Correct).All(cell => cell.Text.Length == 0 || IsSyllable(cell.Text));

    /// <summary>Whether a word goes in squares, one syllable each: Hangul only, without spaces, and short.</summary>
    public static bool InSquares(string? text) =>
        Cells(text) is { Length: > 0 and <= MostSquares } cells && cells.All(IsSyllable);

    public static ImmutableArray<string> Cells(string? text)
    {
        var elements = StringInfo.GetTextElementEnumerator((text ?? string.Empty).Trim().Normalize(NormalizationForm.FormC));
        var cells = ImmutableArray.CreateBuilder<string>();
        while (elements.MoveNext())
            cells.Add(elements.GetTextElement());
        return cells.ToImmutable();
    }

    public static AnswerComparison Of(string? wrote, string? correct) => Of(wrote, correct, StringComparison.OrdinalIgnoreCase);

    /// <param name="letters">Whether a capital is a difference, as in a German sentence.</param>
    internal static AnswerComparison Of(string? wrote, string? correct, StringComparison letters)
    {
        var (from, to) = (Cells(wrote), Cells(correct));
        return Of(from, to, (i, j) => Same(from[i], to[j], letters));
    }

    /// <summary>
    /// Two sentences, word by word: a place is a word. A word stands beside the one it is most like.
    /// Capitals count, but not at the start, where the field leaves them out.
    /// <see cref="SentenceComparison"/> is what to show of them.
    /// </summary>
    internal static AnswerComparison OfSentences(string? wrote, string? correct)
    {
        var (from, to) = (Words(wrote), Words(correct));
        return Of(from, to, (i, j) => Same(from[i], to[j], i == 0 && j == 0 ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal),
            (i, j) => Of(from[i], to[j]).Differences);
    }

    private static ImmutableArray<string> Words(string? text) =>
        [.. (text ?? string.Empty).Normalize(NormalizationForm.FormC).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)];

    private static AnswerComparison Of(ImmutableArray<string> from, ImmutableArray<string> to, Func<int, int, bool> same, Func<int, int, int>? apart = null)
    {
        // The fewest changes, and among those the fewest added or left out: replacing one is preferred.
        // Then the ones that are the most alike.
        var cost = new (int Changes, int Gaps, int Apart)[from.Length + 1, to.Length + 1];
        for (var i = 0; i <= from.Length; i++)
            for (var j = 0; j <= to.Length; j++)
            {
                if (i == 0 || j == 0)
                {
                    cost[i, j] = (i + j, i + j, 0);
                    continue;
                }
                var beside = cost[i - 1, j - 1];
                if (!same(i - 1, j - 1))
                    beside = (beside.Changes + 1, beside.Gaps, beside.Apart + (apart?.Invoke(i - 1, j - 1) ?? 0));
                cost[i, j] = Least(beside, Gap(cost[i - 1, j]), Gap(cost[i, j - 1]));
            }

        List<AnswerCell> left = [], right = [];
        for (int i = from.Length, j = to.Length; i > 0 || j > 0;)
        {
            var alike = i > 0 && j > 0 && same(i - 1, j - 1);
            // Where it makes no difference the gap comes late, so 고르어요 and 골라요 line up from the stem.
            if (alike && cost[i, j] == cost[i - 1, j - 1])
            {
                left.Add(new(from[--i], false));
                right.Add(new(to[--j], false));
            }
            else if (i > 0 && cost[i, j] == Gap(cost[i - 1, j]))
            {
                left.Add(new(from[--i], true));
                right.Add(new(string.Empty, true));
            }
            else if (j > 0 && cost[i, j] == Gap(cost[i, j - 1]))
            {
                left.Add(new(string.Empty, true));
                right.Add(new(to[--j], true));
            }
            else
            {
                left.Add(new(from[--i], true));
                right.Add(new(to[--j], true));
            }
        }
        left.Reverse();
        right.Reverse();
        return new([.. left], [.. right]);
    }

    private static (int, int, int) Gap((int Changes, int Gaps, int Apart) cost) => (cost.Changes + 1, cost.Gaps + 1, cost.Apart);

    private static (int, int, int) Least(params ReadOnlySpan<(int, int, int)> costs)
    {
        var least = costs[0];
        foreach (var cost in costs[1..])
            if (cost.CompareTo(least) < 0)
                least = cost;
        return least;
    }

    private static bool Same(string a, string b, StringComparison letters) => string.Equals(Bare(a), Bare(b), letters);

    // A full stop at the end of a word is no difference; a mark on its own is itself.
    internal static string Bare(string cell) => cell.TrimEnd('.', ',', '!', '?', '。', '、', '，', '！', '？') is { Length: > 0 } bare ? bare : cell;

    private static bool IsSyllable(string cell) => cell is [>= '가' and <= '힣'];
}
