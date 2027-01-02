using System.Collections.Immutable;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Shared.Services;

/// <summary>A sentence under a caption. <paramref name="Marked"/> is null when nothing in it is marked.</summary>
/// <param name="Wrong">Its marks are what was wrong; otherwise they are what is right.</param>
public sealed record SentenceLine(string Id, string Caption, string Text, ImmutableArray<SentenceWord>? Marked, bool Wrong, string? Meaning, bool Quiet = false);

/// <summary>What the feedback on a sentence says.</summary>
/// <param name="IsRight">There is nothing to change; only this has the colour of a right answer.</param>
/// <param name="Lines">The learner's sentence, and what it is held against.</param>
/// <param name="Spoken">All of it in one line, for a screen reader.</param>
public sealed record SentenceFeedbackText(string Title, bool IsRight, string? Reason, ImmutableArray<SentenceLine> Lines, string Scores, string Spoken);

/// <summary>A sentence in the list at the finish.</summary>
/// <param name="Wrote">What the learner had there, with its label.</param>
public sealed record SentenceFinishLine(string Text, ImmutableArray<SentenceWord>? Marked, string? Meaning, string? Wrote);

public sealed record SentenceFinishGroup(SentenceVerdict Verdict, string Title, ImmutableArray<SentenceFinishLine> Lines);

/// <summary>What the finish says: the message, what follows it, the averages, and the sentences, with the ones to learn from first.</summary>
public sealed record SentenceFinishText(string Label, string Title, string? Body, string? Average, ImmutableArray<SentenceFinishGroup> Groups);

/// <summary>
/// What the activities that grade a sentence say about it, the same on every client. Built with a
/// client's own lookup of a text key.
/// </summary>
public sealed class SentenceText(Func<string, string> text)
{
    private const int MostWordsInAPhrase = 3;

    // Endings that nothing but a noun takes: 은, 는 and 을 also end verbs (먹은, 먹을), so between themselves they prove nothing.
    private static readonly string[] Particles = ["에서", "에게", "한테", "으로", "까지", "부터", "이랑", "이", "가", "을", "를", "은", "는", "에", "의", "로", "와", "과", "랑", "도"];
    private static readonly string[] VerbEndings = ["은", "는", "을"];

    /// <summary>The wording shared with Daily Review.</summary>
    public DailyReviewText Answers { get; } = new(text);

    public string this[string key] => text(key);

    public string Format(string key, params object[] args) => Answers.Format(key, args);

    // ---- Feedback -------------------------------------------------------------------------------

    /// <param name="language">The language being learned, as the learner reads its name.</param>
    public SentenceFeedbackText Feedback(WrittenSentence sentence, string language)
    {
        var correction = sentence.Correction;
        var title = this[sentence.Verdict switch
        {
            SentenceVerdict.Right => "Sentence_NothingToChange",
            SentenceVerdict.Change => IsOne(correction.Compared!) ? "Sentence_OneToChange" : "Sentence_SomeToChange",
            SentenceVerdict.Picture => "Sentence_LookAgain",
            _ => correction.Suggested is null ? "Sentence_Checked" : "Sentence_Compare",
        }];
        var reason = sentence.Verdict == SentenceVerdict.Picture
            // The two sentences say what is different. Without one that is true, the grader does.
            ? $"{Format("Sentence_LanguageIsRight", language)} {(sentence is { True: null, Reason: { } why } ? why : this["Sentence_PictureShowsElse"])}" : sentence.Reason;
        if (!sentence.NotUsed.IsDefaultOrEmpty)
            reason = string.Join('\n', new[] { Format("Writing_NoneUsed", string.Join(", ", sentence.NotUsed)), reason }.Where(part => !string.IsNullOrWhiteSpace(part)));
        var lines = ImmutableArray.CreateBuilder<SentenceLine>();
        void Wrote(ImmutableArray<SentenceWord>? marked, string? meaning) => lines.Add(new("wrote", this["DailyReview_YouWrote"], sentence.Wrote, marked, true, meaning));
        switch (sentence)
        {
            case { Verdict: SentenceVerdict.Change }:
                Wrote(correction.Compared!.Wrote, null);
                lines.Add(new("corrected", this["DailyReview_Corrected"], correction.Corrected!, correction.Compared.Correct, false, sentence.Meaning));
                break;
            case { Verdict: SentenceVerdict.Picture, True: { } seen }:
                Wrote(seen.Compared?.Wrote, sentence.Meaning);
                lines.Add(new("true", this["Sentence_InPicture"], seen.Text, seen.Compared?.Correct, false, seen.Meaning));
                break;
            default:
                // What it was asked to say belongs to the sentence that says it.
                var says = sentence is { Verdict: SentenceVerdict.Compare, Asked: true } && correction.Suggested is not null;
                Wrote(null, says ? null : sentence.Meaning);
                if (correction.Suggested is { } suggested)
                    lines.Add(new("suggested", this["Common_Suggested"].TrimEnd(':'), suggested, null, false, says ? sentence.Meaning : null));
                else if (correction.AnotherWay is { } other)
                    lines.Add(new("another", this["VocabQuiz_AnotherWay"], other, null, false, null, Quiet: true));
                break;
        }
        return new(title, sentence.Verdict == SentenceVerdict.Right, reason, lines.ToImmutable(),
            Format("VocabQuiz_SentenceScores", (int)Math.Round(sentence.Accuracy), (int)Math.Round(sentence.Fluency)),
            string.Join(' ', new[] { title + "." }.Concat(lines.Select(line => $"{line.Caption}: {line.Text}")).Append(reason).Where(part => !string.IsNullOrWhiteSpace(part))));
    }

    // Words side by side are one place, but two that are missing are not one thing.
    private static bool IsOne(SentenceComparison compared) =>
        compared.Places == 1 && compared.Wrote.Zip(compared.Correct).Count(pair => pair.First.Parts.IsEmpty != pair.Second.Parts.IsEmpty) <= 1;

    // ---- The finish -----------------------------------------------------------------------------

    /// <param name="countsRight">Says how many were right; for a title that already does, false.</param>
    public SentenceFinishText Finish(string label, string title, IReadOnlyCollection<WrittenSentence> sentences, bool countsRight)
    {
        var groups = sentences.GroupBy(sentence => sentence.Verdict)
            .OrderBy(group => group.Key switch { SentenceVerdict.Change => 0, SentenceVerdict.Picture => 1, SentenceVerdict.Compare => 2, _ => 3 })
            .Select(group => new SentenceFinishGroup(group.Key, this[group.Key switch
            {
                SentenceVerdict.Change => "DailyReview_Corrected",
                SentenceVerdict.Picture => "Sentence_LookAgain",
                SentenceVerdict.Compare => "Sentence_Checked",
                _ => group.Count() == 1 ? "Sentence_RightAsWrittenOne" : "Sentence_RightAsWritten",
            }], [.. group.Select(Line)])).ToImmutableArray();
        var right = sentences.Count(sentence => sentence.Verdict == SentenceVerdict.Right);
        var count = !countsRight || right == 0 ? null
            : right < sentences.Count ? Answers.Count("Sentence_WereRight", right)
            : this[right == 1 ? "Sentence_ItWasRight" : "Sentence_AllRight"];
        var remember = ToRemember([.. sentences.Where(sentence => sentence.Verdict == SentenceVerdict.Change).Select(sentence => sentence.Correction.Compared!)]);
        return new(label, title, string.Join(' ', new[] { count, remember }.Where(part => part is not null)) is { Length: > 0 } body ? body : null,
            sentences.Count == 0 ? null : Format("Sentence_Average", Average(sentence => sentence.Accuracy), Average(sentence => sentence.Fluency)), groups);

        int Average(Func<WrittenSentence, double> score) => (int)Math.Round(sentences.Average(score));
    }

    private SentenceFinishLine Line(WrittenSentence sentence) => sentence switch
    {
        { Verdict: SentenceVerdict.Change, Correction: { Compared: { } compared, Corrected: { } corrected } } =>
            new(corrected, compared.Correct, sentence.Meaning, Wrote(compared, sentence.Wrote)),
        { Verdict: SentenceVerdict.Picture, True: { } seen } => new(seen.Text, seen.Compared?.Correct, seen.Meaning, Wrote(seen.Compared, sentence.Wrote)),
        { Verdict: SentenceVerdict.Compare, Correction.Suggested: { } suggested } => new(suggested, null, sentence.Meaning, Wrote(null, sentence.Wrote)),
        _ => new(sentence.Wrote, null, sentence.Meaning, null),
    };

    /// <summary>The words that changed; the whole sentence when there are many. Null when there was only something missing.</summary>
    private string? Wrote(SentenceComparison? compared, string sentence)
    {
        if (compared is null)
            return Format("VocabQuiz_YouWrote", sentence);
        var words = compared.Wrote.Where(word => word.Text.Length > 0).ToList();
        var (changed, before) = (string.Empty, -1);
        var count = 0;
        for (var at = 0; at < words.Count; at++)
            if (words[at].Parts.Any(part => part.Differs))
            {
                changed += (before < 0 ? string.Empty : at == before + 1 ? " " : ", ") + AnswerComparison.Bare(words[at].Text);
                (before, count) = (at, count + 1);
            }
        return count == 0 ? null : Format("VocabQuiz_YouWrote", count > MostWordsInAPhrase ? sentence : changed);
    }

    /// <summary>What the corrections have in common, or the corrected words as they stand in the sentence. Null when neither is short.</summary>
    private string? ToRemember(IReadOnlyList<SentenceComparison> corrections)
    {
        if (corrections.Count == 0)
            return null;
        var particles = corrections.Select(Particle).ToList();
        if (particles.All(particle => particle is not null))
            return corrections.Count switch
            {
                1 => Format("Sentence_ParticleOne", particles[0]!),
                2 when particles[0] != particles[1] => Format("Sentence_ParticleTwo", particles[0]!, particles[1]!),
                _ => Format("Sentence_ParticleAll", corrections.Count),
            };
        var phrases = corrections.Select(Phrase).ToList();
        return (corrections.Count, phrases.All(phrase => phrase is not null)) switch
        {
            (1, true) => Format("Sentence_RememberOne", phrases[0]!),
            (2, true) when phrases[0] != phrases[1] => Format("Sentence_RememberTwo", phrases[0]!, phrases[1]!),
            _ => null,
        };
    }

    /// <summary>The particle that was put right, when that is all that was.</summary>
    internal static string? Particle(SentenceComparison compared)
    {
        if (compared.Places != 1)
            return null;
        var changed = compared.Wrote.Zip(compared.Correct).Where(pair => pair.Second.Parts.Any(part => part.Differs) || pair.First.Parts.Any(part => part.Differs)).ToList();
        if (changed is not [var (from, to)])
            return null;
        var (wrote, correct) = (AnswerComparison.Bare(from.Text), AnswerComparison.Bare(to.Text));
        foreach (var had in Particles.Where(particle => wrote.EndsWith(particle, StringComparison.Ordinal) && wrote.Length > particle.Length))
        {
            var noun = wrote[..^had.Length];
            var needs = correct.StartsWith(noun, StringComparison.Ordinal) ? correct[noun.Length..] : string.Empty;
            if (Particles.Contains(needs) && !(VerbEndings.Contains(had) && VerbEndings.Contains(needs)))
                return needs;
        }
        return null;
    }

    /// <summary>The corrected words with the word after them, or the one before at the end: 약속에 늦었어요.</summary>
    internal static string? Phrase(SentenceComparison compared)
    {
        var words = compared.Correct.Where(word => word.Text.Length > 0).ToList();
        var first = words.FindIndex(word => word.Parts.Any(part => part.Differs));
        var last = words.FindLastIndex(word => word.Parts.Any(part => part.Differs));
        if (first < 0 || last - first >= MostWordsInAPhrase)
            return null;
        if (first == last)
            if (last < words.Count - 1)
                last++;
            else if (first > 0)
                first--;
        return string.Join(' ', words.Skip(first).Take(last - first + 1).Select((word, at) => at == last - first ? AnswerComparison.Bare(word.Text) : word.Text));
    }
}
