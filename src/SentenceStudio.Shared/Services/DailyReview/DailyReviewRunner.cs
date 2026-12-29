using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.DailyReview;

/// <summary>A grader's word on a sentence; <see cref="UsedRight"/> null means it could not be graded.</summary>
public sealed record DailyReviewSentenceGrade(bool? UsedRight, string? Feedback, string? Model)
{
    public static DailyReviewSentenceGrade Unavailable { get; } = new(null, null, null);

    /// <summary>
    /// The quiz's grade. One that did not find the word is no verdict: the learner is told apart from
    /// that case before grading (<see cref="DailyReviewRunner.SendsBack"/>), so here it is the grader
    /// that did not recognize a form (익숙해졌어요 for 익숙하다).
    /// </summary>
    public static DailyReviewSentenceGrade From(VocabQuizSentenceGrade grade) =>
        grade.GradeUnavailable || !grade.HasVerifiedTargetUse ? Unavailable
            : new(grade.UsageCorrect, NullIfBlank(grade.UsageExplanation), NullIfBlank(grade.RecommendedSentence));

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>The two things Daily Review asks AI for. Neither ever makes a conjugated form.</summary>
public interface IDailyReviewLanguageHelp
{
    /// <summary>Whether the sentence uses the word rightly. Throws or answers Unavailable when it cannot say.</summary>
    Task<DailyReviewSentenceGrade> GradeAsync(string owner, string sentence, VocabularyWord word, string targetLanguage,
        string nativeLanguage, CancellationToken cancellationToken);

    /// <summary>The model's plain answer to <see cref="DailyReviewPhrases.Prompt"/>; null when there is none.</summary>
    Task<string?> WritePhraseAsync(string owner, string prompt, CancellationToken cancellationToken);
}

/// <summary>
/// Runs one Daily Review session or quick pass for a learner: loads the day, applies what they do and
/// saves each change. It holds the session across every layout; the client adds its own lock, timer,
/// audio and text. A save that fails is kept and sent with the next one, so an answer is never lost.
/// </summary>
public sealed class DailyReviewRunner(
    IDailyReviewStore store, IDailyReviewLanguageHelp help, IPlanDateContext date, string owner, DailyReviewMode mode = DailyReviewMode.Session)
{
    private readonly List<DailyReviewSave> _unsaved = [];
    private int _round;
    private string? _sentBack;

    public DailyReviewDay? Day { get; private set; }
    public DailyReviewSession? Session { get; private set; }

    /// <summary>True while something the learner did is not saved yet.</summary>
    public bool HasUnsaved => _unsaved.Count > 0;

    /// <summary>
    /// Reads the day and takes up its session. False when there is no learner, profile or language;
    /// true with no <see cref="Session"/> when Conjugation has no word to ask about.
    /// </summary>
    public async Task<bool> LoadAsync(CancellationToken cancellationToken = default)
    {
        Day = await store.ReadDayAsync(owner, date, cancellationToken).ConfigureAwait(false);
        Session = Day is null ? null : mode switch
        {
            DailyReviewMode.QuickPass => Day.OpenQuickPass(),
            DailyReviewMode.Conjugation => DailyReviewSession.CreateConjugation(Day.Material, _round),
            _ => Day.Open(),
        };
        // A plan made after the session was finished gets its step marked done too.
        if (mode == DailyReviewMode.Session && Session is { State.Finished: true } finished)
            await SaveAsync(finished.Save(), cancellationToken).ConfigureAwait(false);
        return Day is not null;
    }

    /// <summary>Another Conjugation round, with the next words.</summary>
    public bool NextRound()
    {
        if (mode != DailyReviewMode.Conjugation || Day is null || Session is not { State.Finished: true })
            return false;
        Session = DailyReviewSession.CreateConjugation(Day.Material, ++_round);
        return Session is not null;
    }

    /// <summary>"Not today": ends the offer of a quick pass for the day without asking anything.</summary>
    public async Task<bool> DeclineQuickPassAsync(CancellationToken cancellationToken = default)
    {
        if (mode != DailyReviewMode.QuickPass || Session is not { } session)
            return false;
        await SaveAsync(new(session.State with { Finished = true }), cancellationToken).ConfigureAwait(false);
        return !HasUnsaved;
    }

    /// <summary>Applies a change to the session and saves it. False, saving nothing, when the session refused it.</summary>
    public async Task<bool> ApplyAsync(Func<DailyReviewSession, bool> change, CancellationToken cancellationToken = default)
    {
        if (Session is not { } session || !change(session))
            return false;
        await SaveAsync(session.Save(), cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Goes to the next step, saving the answer and any visit it settled.</summary>
    public async Task<bool> NextAsync(CancellationToken cancellationToken = default)
    {
        if (Session?.Next(date.UtcNow) is not { } save)
            return false;
        await SaveAsync(save, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Sends what could not be saved before. True when nothing is left.</summary>
    public Task<bool> RetryAsync(CancellationToken cancellationToken = default) => FlushAsync(cancellationToken);

    /// <summary>
    /// Asks the grader about a sentence. Changes nothing; the caller applies the answer with
    /// <see cref="ApplyGradeAsync"/> once it knows the step is still on screen. When no grader can
    /// say, a sentence that does not use the word is still told apart from one nobody read.
    /// </summary>
    public async Task<DailyReviewSentenceGrade> GradeAsync(DailyReviewStep step, string sentence, CancellationToken cancellationToken)
    {
        var material = Day!.Material;
        try
        {
            return await help.GradeAsync(owner, sentence, new VocabularyWord
            {
                Id = step.WordId, TargetLanguageTerm = step.Word, NativeLanguageTerm = step.Meaning, Language = material.Language, UserProfileId = owner,
            }, material.Language, material.NativeLanguage, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            GradeFailure = ex;
            return DailyReviewSentenceGrade.Unavailable;
        }
    }

    /// <summary>Why the last sentence was not graded, for the client's log.</summary>
    public Exception? GradeFailure { get; private set; }

    public Task<bool> ApplyGradeAsync(string stepId, string sentence, DailyReviewSentenceGrade grade, int responseTimeMs,
        CancellationToken cancellationToken = default) =>
        ApplyAsync(session => session.Current?.Id == stepId
            && session.Sentence(sentence, grade.UsedRight, grade.Feedback, grade.Model, responseTimeMs, date.UtcNow), cancellationToken);

    /// <summary>
    /// Whether to send a Korean sentence back because the word is not in it, in any form: that is
    /// no miss. Only once for a sentence, since a rare form may go unrecognized; checked again
    /// unchanged, it goes to the grader. Other languages always go to the grader, which knows their forms.
    /// </summary>
    public bool SendsBack(DailyReviewStep step, string sentence)
    {
        sentence = sentence.Trim();
        if (step.Word.All(c => c is not (>= '가' and <= '힣')) || sentence == _sentBack || UsesWord(step, sentence))
            return false;
        _sentBack = sentence;
        return true;
    }

    private static bool UsesWord(DailyReviewStep step, string sentence) =>
        KoreanPredicateMatcher.Contains(sentence, step.Word)
        || sentence.Contains(step.Word.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A phrase for a word that has no saved example: written by AI around the form the rules made,
    /// and used only when it holds that form. The form alone stands when none can be had.
    /// </summary>
    public async Task<(string Phrase, string? Meaning)?> WritePhraseAsync(DailyReviewStep step, CancellationToken cancellationToken)
    {
        if (step is not { Kind: DailyReviewStepKind.Say, Answers: [var form, ..] })
            return null;
        var material = Day!.Material;
        try
        {
            return DailyReviewPhrases.Read(await help.WritePhraseAsync(owner,
                DailyReviewPhrases.Prompt(form, step.Word, step.Meaning, material.Language, material.NativeLanguage), cancellationToken)
                .ConfigureAwait(false), form);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            GradeFailure = ex;
            return null;
        }
    }

    private async Task SaveAsync(DailyReviewSave save, CancellationToken cancellationToken)
    {
        // A Conjugation round leaves nothing behind but its minutes.
        if (mode == DailyReviewMode.Conjugation)
            return;
        // Only the newest session matters; every answer and visit does.
        _unsaved.RemoveAll(older => older is { Answer: null, Word: null });
        _unsaved.Add(save);
        await FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> FlushAsync(CancellationToken cancellationToken)
    {
        while (_unsaved.Count > 0)
        {
            try
            {
                if (!await store.SaveAsync(owner, _unsaved[0], date.UtcNow, cancellationToken).ConfigureAwait(false))
                    return false;
            }
            // EF wraps the database's own exception; a device's plain SQL does not.
            catch (Exception ex) when (ex is System.Data.Common.DbException || ex.InnerException is System.Data.Common.DbException)
            {
                SaveFailure = ex;
                return false;
            }
            _unsaved.RemoveAt(0);
        }
        SaveFailure = null;
        return true;
    }

    /// <summary>Why the last save failed, for the client's log; null once everything is saved.</summary>
    public Exception? SaveFailure { get; private set; }
}

/// <summary>The one phrase Daily Review asks AI to write, and what makes an answer usable.</summary>
public static class DailyReviewPhrases
{
    public const int LongestPhrase = 40;

    public static string Prompt(string form, string word, string meaning, string targetLanguage, string nativeLanguage) =>
        $"""
        Write one short, natural {targetLanguage} sentence for a learner to say aloud.
        It must contain this exact word form, unchanged: {form}
        (from {word}, "{meaning}")
        Use 2 to 5 words, common beginner vocabulary and the polite 요 style if the language is Korean.
        Reply with exactly two lines and nothing else: the {targetLanguage} sentence, then its {nativeLanguage} translation.
        """;

    /// <summary>The phrase and its meaning, or null when the answer does not hold the form or is not a phrase.</summary>
    public static (string Phrase, string? Meaning)? Read(string? answer, string form)
    {
        var lines = (answer ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Trim('"', '“', '”', '*', '`', ' ')).Where(line => line.Length > 0).ToArray();
        if (lines.Length is 0 or > 2)
            return null;
        var phrase = lines[0];
        if (phrase.Length > LongestPhrase || !phrase.Contains(form, StringComparison.Ordinal))
            return null;
        // Whole words: 들었어요 inside 흔들었어요 is another verb.
        var at = phrase.IndexOf(form, StringComparison.Ordinal);
        if (at > 0 && char.IsLetter(phrase[at - 1]))
            return null;
        // A Korean phrase with Latin letters mixes in the translation or a romanization.
        if (form.Any(c => c is >= '가' and <= '힣') && phrase.Any(char.IsAsciiLetter))
            return null;
        return (phrase, lines.Length == 2 ? lines[1] : null);
    }
}
