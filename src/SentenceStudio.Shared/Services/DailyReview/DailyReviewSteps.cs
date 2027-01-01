using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Services.DailyReview;

/// <summary>
/// Builds the steps of a Daily Review session (docs/daily-review-plan.md, "Steps"). Everything
/// that looks random comes from the day and the word, so two devices build the same steps.
/// </summary>
internal static class DailyReviewSteps
{
    private const int WrongChoices = 2;
    private const int FormTiles = 3;
    private const int ConjugationWords = 3;

    /// <summary>
    /// A visit: recalled first and unaided, then a sentence; the forms too when one was missed.
    /// After a missed visit, only what was missed.
    /// </summary>
    public static IEnumerable<DailyReviewStep> Visit(DailyReviewMaterial material, DailyReviewWordInfo word)
    {
        var missed = DailyReviewRules.MissedSteps(word.Row?.MissedStep);
        var forms = missed.Any(IsFormStep) || missed.IsEmpty && word.MissedForm;
        var steps = new List<DailyReviewStep>();
        if (missed.IsEmpty || missed.Contains(DailyReviewStepKind.Recall))
            steps.Add(Recall(material, word, DailyReviewStage.Returning));
        if (forms)
            steps.AddRange(Forms(material, word, DailyReviewStage.Returning));
        if (missed.IsEmpty || missed.Contains(DailyReviewStepKind.Sentence))
            steps.Add(Sentence(word, DailyReviewStage.Returning));
        // A row whose missed step can no longer be asked (its word was edited) is still visited.
        return steps.Count > 0 ? steps : [Recall(material, word, DailyReviewStage.Returning)];
    }

    /// <summary>A new pick's turn. Its form steps are added when <see cref="DailyReviewStepKind.MeaningForm"/> is missed.</summary>
    public static IEnumerable<DailyReviewStep> Turn(DailyReviewMaterial material, DailyReviewWordInfo word)
    {
        if (Choice(material, word, DailyReviewStepKind.Meaning, DailyReviewStage.New) is { } meaning)
            yield return meaning;
        if (MeaningForm(material, word) is { } form)
            yield return form;
        yield return Recall(material, word, DailyReviewStage.New);
        yield return Say(material, word);
        yield return Sentence(word, DailyReviewStage.New);
    }

    /// <summary>What changed (when the stem changes), spot the forms, then type them.</summary>
    public static IEnumerable<DailyReviewStep> Forms(DailyReviewMaterial material, DailyReviewWordInfo word,
        DailyReviewStage stage)
    {
        if (Read(material, word) is not { } read)
            yield break;
        var step = Base(word, DailyReviewStepKind.WhatChanged, stage) with
        {
            IsRepair = true, Word = read.Dictionary, Prompt = read.Dictionary, PromptIsTarget = true, StemClass = read.Class,
        };
        if (read.Class != KoreanStemClass.Regular)
            yield return step with
            {
                // What stays first, then what changes.
                Rows = [.. new[] { KoreanForm.And, KoreanForm.If, KoreanForm.ModifierPresent, KoreanForm.PolitePresent, KoreanForm.PolitePast }
                    .Select(form => KoreanFormRules.Make(read, form)).OfType<string>()
                    .Select(text => new DailyReviewFormRow(text, !KoreanFormRules.KeepsStem(read, text), KoreanFormRules.WordPart(read, text)))
                    .OrderBy(row => row.Changes)],
            };
        if (Spot(material, read, step) is { } spot)
            yield return spot;
        KoreanForm[] typed = read.Class == KoreanStemClass.Regular
            ? [KoreanForm.If, KoreanForm.PolitePast]
            : [KoreanForm.If, KoreanForm.PolitePresent, KoreanForm.PolitePast];
        foreach (var form in typed)
            yield return TypeForm(read, step, form);
    }

    /// <summary>
    /// One question for each word: a form that was missed earlier today typed again, the meaning of
    /// another verb or adjective, and the word itself for the rest.
    /// </summary>
    public static IEnumerable<DailyReviewStep> Mix(DailyReviewMaterial material, IEnumerable<DailyReviewWordInfo> words,
        DailyReviewStage stage, IReadOnlyDictionary<string, DailyReviewStep>? missedForms = null) =>
        words.OrderBy(word => Order(material, "mix", word.WordId), StringComparer.Ordinal).Select(word =>
        {
            if (missedForms?.GetValueOrDefault(word.WordId) is { } missed)
                return missed with { Id = StepId(word.WordId, DailyReviewStepKind.TypeForm, stage) + ":" + missed.Form, Stage = stage, IsRepair = false };
            var kind = Read(material, word) is not null ? DailyReviewStepKind.MixMeaning : DailyReviewStepKind.MixWord;
            return Choice(material, word, kind, stage) ?? Recall(material, word, stage);
        });

    /// <summary>A Conjugation round: each word's forms recognized, then made. Later rounds take the next words.</summary>
    public static IEnumerable<DailyReviewStep> ConjugationRound(DailyReviewMaterial material,
        IReadOnlyList<DailyReviewWordInfo> words, int round)
    {
        var known = words.Where(word => Read(material, word) is not null)
            .DistinctBy(word => Read(material, word)!.Dictionary)
            .OrderBy(word => Order(material, "forms", word.WordId), StringComparer.Ordinal).ToArray();
        return Enumerable.Range(0, Math.Min(ConjugationWords, known.Length))
            .Select(i => known[(round * ConjugationWords + i) % known.Length]).DistinctBy(word => word.WordId)
            .SelectMany(word => Forms(material, word, DailyReviewStage.Forms)).Select(step => step with { IsRepair = false });
    }

    public static bool IsFormStep(DailyReviewStepKind kind) =>
        kind is DailyReviewStepKind.MeaningForm or DailyReviewStepKind.SpotForms or DailyReviewStepKind.TypeForm;

    /// <summary>What a visit starts with, before the session is made: the start screen says how it is asked.</summary>
    public static DailyReviewStepKind FirstOf(DailyReviewMaterial material, DailyReviewWordInfo word) => Visit(material, word).First().Kind;

    private static DailyReviewStep Recall(DailyReviewMaterial material, DailyReviewWordInfo word, DailyReviewStage stage)
    {
        // A polite form of the right word is the right word.
        var forms = Read(material, word) is { } read
            ? new[] { KoreanForm.PolitePresent, KoreanForm.PolitePast }.Select(form => KoreanFormRules.Make(read, form)).OfType<string>()
            : [];
        return Base(word, DailyReviewStepKind.Recall, stage) with
        {
            Prompt = word.Meaning, Answers = [word.Target, .. forms],
            PickedOn = stage == DailyReviewStage.Returning ? word.Row?.PickedOn : null,
        };
    }

    private static DailyReviewStep Sentence(DailyReviewWordInfo word, DailyReviewStage stage) =>
        Base(word, DailyReviewStepKind.Sentence, stage) with { Prompt = word.Target, PromptIsTarget = true };

    public static DailyReviewStep Again(DailyReviewAgain word) =>
        Sentence(new(word.WordId, word.Target, word.Meaning), DailyReviewStage.Mix) with { Places = word.Places, PlaceCount = word.Count };

    private static DailyReviewStep Say(DailyReviewMaterial material, DailyReviewWordInfo word)
    {
        var step = Base(word, DailyReviewStepKind.Say, DailyReviewStage.New) with { PromptIsTarget = true };
        if (!string.IsNullOrWhiteSpace(word.Example))
            return step with { Prompt = word.Example.Trim(), PromptMeaning = word.ExampleMeaning };
        // The form a written phrase has to hold, and what is said when none can be written.
        var form = Read(material, word) is { } read ? KoreanFormRules.Make(read, KoreanForm.PolitePast) : null;
        return step with { Prompt = form ?? word.Target, Answers = [form ?? word.Target] };
    }

    private static DailyReviewStep? MeaningForm(DailyReviewMaterial material, DailyReviewWordInfo word)
    {
        if (Read(material, word) is not { } read || KoreanFormRules.Make(read, KoreanForm.PolitePast) is not { } text)
            return null;
        return Choice(material, word, DailyReviewStepKind.MeaningForm, DailyReviewStage.New, text) is { } step
            ? step with { Word = read.Dictionary, Form = KoreanForm.PolitePast } : null;
    }

    private static DailyReviewStep? Choice(DailyReviewMaterial material, DailyReviewWordInfo word,
        DailyReviewStepKind kind, DailyReviewStage stage, string? form = null)
    {
        var asksWord = kind == DailyReviewStepKind.MixWord;
        var step = Base(word, kind, stage) with { Prompt = form ?? (asksWord ? word.Meaning : word.Target), PromptIsTarget = !asksWord };
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        used.UnionWith(Senses(word.Meaning));
        var wrong = new List<DailyReviewWordInfo>();
        // Words of the same kind first: "to borrow" beside "to win", not beside "a cup".
        foreach (var other in material.Pool
                     .Where(other => other.WordId != word.WordId && !string.Equals(other.Target, word.Target, StringComparison.Ordinal))
                     .OrderBy(other => SameKind(word, other) ? 0 : 1)
                     .ThenBy(other => Order(material, word.WordId + kind, other.WordId), StringComparer.Ordinal))
        {
            if (Senses(other.Meaning).Any(used.Contains))
                continue;
            // 들었어요 is a form of 듣다 and of 들다: the other word would be right too.
            if (form is not null && Read(material, other) is { } read && KoreanFormRules.Accepted(read).Contains(form))
                continue;
            used.UnionWith(Senses(other.Meaning));
            wrong.Add(other);
            if (wrong.Count == WrongChoices)
                break;
        }
        if (wrong.Count < WrongChoices)
            return null;
        string Text(DailyReviewWordInfo other) => asksWord ? other.Target : other.Meaning;
        string Note(DailyReviewWordInfo other) => asksWord ? other.Meaning : other.Target;
        return step with
        {
            Options = [.. wrong.Select(other => new DailyReviewOption(Text(other), false, Note(other)))
                .Append(new DailyReviewOption(Text(word), true, Note(word)))
                .OrderBy(option => Order(material, step.Id, option.Text), StringComparer.Ordinal)],
        };
    }

    private static DailyReviewStep? Spot(DailyReviewMaterial material, KoreanPredicate read, DailyReviewStep step)
    {
        var accepted = KoreanFormRules.Accepted(read);
        var other = KoreanFormRules.LookAlike(read);
        var alike = other is { } found ? KoreanFormRules.Accepted(found.Word) : new HashSet<string>();
        KoreanForm[] forms = [KoreanForm.If, KoreanForm.And, KoreanForm.ModifierPresent, KoreanForm.But, KoreanForm.PolitePresent, KoreanForm.PolitePast];
        var right = forms.Select(form => KoreanFormRules.Make(read, form)).OfType<string>()
            .Where(text => !alike.Contains(text)).Distinct(StringComparer.Ordinal).Take(FormTiles).ToArray();
        var wrong = other is { } look
            ? forms.Select(form => KoreanFormRules.Make(look.Word, form)).OfType<string>()
                .Where(text => !accepted.Contains(text)).Distinct(StringComparer.Ordinal).Take(FormTiles).ToArray()
            : [];
        var fromLookAlike = wrong.Length == FormTiles;
        if (!fromLookAlike)
            wrong = [.. KoreanFormRules.Misspelled(read).Take(FormTiles)];
        if (right.Length < 2 || wrong.Length < 2)
            return null;
        return step with
        {
            Id = StepId(step.WordId, DailyReviewStepKind.SpotForms, step.Stage),
            Kind = DailyReviewStepKind.SpotForms,
            Rows = [],
            LookAlike = fromLookAlike ? other!.Value.Word.Dictionary : null,
            LookAlikeMeaning = fromLookAlike ? other!.Value.Meaning : null,
            Options = [.. right.Select(text => new DailyReviewOption(text, true))
                .Concat(wrong.Select(text => new DailyReviewOption(text, false, fromLookAlike ? other!.Value.Word.Dictionary : KoreanFormRules.Meant(read, text))))
                .OrderBy(option => Order(material, "spot" + step.WordId, option.Text), StringComparer.Ordinal)],
        };
    }

    private static DailyReviewStep TypeForm(KoreanPredicate read, DailyReviewStep step, KoreanForm form)
    {
        var made = KoreanFormRules.Make(read, form)!;
        // 보아요 is as right as 봐요: the same ending, not merged.
        var ending = made[^1];
        return step with
        {
            Id = StepId(step.WordId, DailyReviewStepKind.TypeForm, step.Stage) + ":" + form,
            Kind = DailyReviewStepKind.TypeForm,
            Rows = [],
            Form = form,
            Ending = KoreanFormRules.EndingOf(read, form),
            Answers = [made, .. KoreanFormRules.Accepted(read).Where(text => text != made && text[^1] == ending
                && IsUnmerged(read, form, text))],
        };
    }

    private static bool IsUnmerged(KoreanPredicate read, KoreanForm form, string text) => form switch
    {
        KoreanForm.PolitePresent => text == read.Dictionary[..^1] + "아요" || text == read.Dictionary[..^1] + "어요" || text == read.Dictionary[..^1] + "여요",
        KoreanForm.PolitePast => text == read.Dictionary[..^1] + "았어요" || text == read.Dictionary[..^1] + "었어요" || text == read.Dictionary[..^1] + "였어요",
        _ => false,
    };

    private static DailyReviewStep Base(DailyReviewWordInfo word, DailyReviewStepKind kind, DailyReviewStage stage) => new()
    {
        Id = StepId(word.WordId, kind, stage), Kind = kind, Stage = stage, WordId = word.WordId,
        Word = word.Target, Meaning = word.Meaning,
    };

    private static string StepId(string wordId, DailyReviewStepKind kind, DailyReviewStage stage) => $"{stage}:{wordId}:{kind}";

    internal static KoreanPredicate? Read(DailyReviewMaterial material, DailyReviewWordInfo word) => Read(material.Language, word);

    private static KoreanPredicate? Read(string language, DailyReviewWordInfo word) =>
        DailyReviewRules.HasForms(language)
            ? KoreanFormRules.Read(word.Target, word.Lemma, word.PartOfSpeech, word.Meaning) : null;

    private static bool SameKind(DailyReviewWordInfo word, DailyReviewWordInfo other) =>
        word.PartOfSpeech is { Length: > 0 } kind ? string.Equals(kind, other.PartOfSpeech, StringComparison.OrdinalIgnoreCase)
            : word.Meaning.StartsWith("to ", StringComparison.OrdinalIgnoreCase) == other.Meaning.StartsWith("to ", StringComparison.OrdinalIgnoreCase);

    /// <summary>"plan, promise" and "promise" would both be right, so a shared sense rules a choice out.</summary>
    private static IEnumerable<string> Senses(string meaning) =>
        meaning.Split([',', ';', '/', '('], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(sense => sense.TrimEnd(')').Trim()).Where(sense => sense.Length > 0);

    private static string Order(DailyReviewMaterial material, string scope, string item) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\u001f', DailyReviewRules.DayKey(material.Day), scope, item))));
}
