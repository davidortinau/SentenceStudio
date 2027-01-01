using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Reading;

namespace SentenceStudio.Services.DailyReview;

/// <summary>A grader's word on a sentence; <see cref="UsedRight"/> null means it could not be graded.</summary>
/// <param name="Model">A sentence to learn from: what this one should have been, or an example.</param>
/// <param name="WordMissing">The word is not in the sentence at all.</param>
/// <param name="Unrecognized">It was graded, and the grader did not find the word it was asked about.</param>
public sealed record DailyReviewSentenceGrade(bool? UsedRight, string? Feedback, string? Model, bool WordMissing = false,
    bool Unrecognized = false)
{
    internal static bool IsHangul(char c) => c is >= '가' and <= '힣';

    public static DailyReviewSentenceGrade Unavailable { get; } = new(null, null, null);

    /// <summary>
    /// The quiz's grade for <paramref name="word"/>. One that did not find a Korean word is no verdict:
    /// a sentence without it is sent back before grading (<see cref="DailyReviewRunner.SendsBack"/>), so
    /// here it is the grader that did not recognize a form (익숙해졌어요 for 익숙하다). In other
    /// languages nothing was checked before, so the word is missing.
    /// </summary>
    public static DailyReviewSentenceGrade From(VocabQuizSentenceGrade grade, string word) =>
        grade.GradeUnavailable ? Unavailable
            : !grade.HasVerifiedTargetUse ? word.Any(IsHangul) ? Unavailable with { Unrecognized = true } : new(false, NullIfBlank(grade.UsageExplanation), null, WordMissing: true)
            : new(grade.UsageCorrect, NullIfBlank(grade.UsageExplanation),
                grade.UsageCorrect ? Correction(grade) : Example(grade));

    /// <summary>
    /// A sentence that uses the word rightly. The learner's own, put right, only when that changed the word:
    /// a correction elsewhere in it leaves the misuse in.
    /// </summary>
    private static string? Example(VocabQuizSentenceGrade grade) =>
        grade.TargetUsedForm is { Length: > 0 } used && Correction(grade) is { } corrected && !corrected.Contains(used, StringComparison.Ordinal)
            ? corrected : SentenceCorrection.Recommended(grade.Sentence, grade.RecommendedSentence);

    /// <summary>
    /// What the sentence should have been; null when nothing is wrong with it. A server that sends no
    /// corrected sentence still recommends one.
    /// </summary>
    private static string? Correction(VocabQuizSentenceGrade grade) =>
        SentenceCorrection.Of(grade.Sentence, grade.CorrectedSentence, null) is { Compared: not null } correction
            ? correction.NeedsChange ? correction.Corrected : null
            : NeedsCorrection(grade) ? SentenceCorrection.Recommended(grade.Sentence, grade.RecommendedSentence) : null;

    /// <summary>
    /// The word can be used well in a sentence that says something wrong (지난 주에 여행 갈 거예요: "last
    /// week I will go"). The grader keeps full accuracy for style alone, so only a meaning that is off
    /// gets a correction, and it is still right.
    /// </summary>
    private static bool NeedsCorrection(VocabQuizSentenceGrade grade) =>
        grade.Accuracy is < 100 && SentenceCorrection.Recommended(grade.Sentence, grade.RecommendedSentence) is { } recommended
        && Letters(recommended) != Letters(grade.Sentence);

    private static string Letters(string text) => string.Concat(text.Where(char.IsLetterOrDigit));

    private static string? NullIfBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}

/// <summary>What Daily Review asks AI for. None of it ever makes a conjugated form.</summary>
public interface IDailyReviewLanguageHelp
{
    /// <summary>Whether the sentence uses the word rightly. Throws or answers Unavailable when it cannot say.</summary>
    Task<DailyReviewSentenceGrade> GradeAsync(string owner, string sentence, VocabularyWord word, string targetLanguage,
        string nativeLanguage, CancellationToken cancellationToken);

    /// <summary>The model's plain answer to <see cref="DailyReviewPhrases.Prompt"/>; null when there is none.</summary>
    Task<string?> WritePhraseAsync(string owner, string prompt, CancellationToken cancellationToken);

    /// <summary>The model's plain answer to <see cref="DailyReviewNotes.Prompt"/>; null when there is none.</summary>
    Task<string?> WriteNoteAsync(string owner, string prompt, CancellationToken cancellationToken);

    /// <summary>The model's answer to <c>ReadingText.TranslationPrompt</c>, which Reading asks too; null when there is none.</summary>
    Task<BulkTranslationResponse?> TranslateAsync(string owner, string prompt, CancellationToken cancellationToken) =>
        Task.FromResult<BulkTranslationResponse?>(null);
}

/// <summary>
/// Runs one Daily Review session or quick pass for a learner: loads the day, applies what they do and
/// saves each change. It holds the session across every layout; the client adds its own lock, timer,
/// audio and text. A save that fails is kept and sent with the next one, so an answer is never lost.
/// </summary>
public sealed class DailyReviewRunner(
    IDailyReviewStore store, IDailyReviewLanguageHelp help, IPlanDateContext date, string owner, DailyReviewMode mode = DailyReviewMode.Session,
    TimeProvider? clock = null)
{
    private readonly List<DailyReviewSave> _unsaved = [];
    private int _round;
    private string? _sentBack;
    private DailyReviewState? _kept;

    /// <summary>The time now. The date context fixes the day, and its own time is when the page was opened.</summary>
    public DateTime UtcNow => (clock ?? TimeProvider.System).GetUtcNow().UtcDateTime;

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
        _kept = Session?.State;
        FindAgain(cancellationToken);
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
        if (Session is not { } session)
            return false;
        DailyReviewSave save;
        lock (session.Sync)
        {
            if (!change(session))
                return false;
            save = session.Save();
        }
        await SaveAsync(save, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>Goes to the next step, saving the answer and any visit it settled.</summary>
    public async Task<bool> NextAsync(CancellationToken cancellationToken = default)
    {
        if (Session is not { } session)
            return false;
        return await GoOnAsync(session, () => session.Next(UtcNow), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>"Later" on "You again": the word rests, and the session goes on.</summary>
    public async Task<bool> LaterAsync(CancellationToken cancellationToken = default) => Session is { } session
        && await GoOnAsync(session, () => session.Later(UtcNow), cancellationToken).ConfigureAwait(false);

    private async Task<bool> GoOnAsync(DailyReviewSession session, Func<DailyReviewSave?> go, CancellationToken cancellationToken)
    {
        DailyReviewSave? save;
        lock (session.Sync)
            save = go();
        if (save is null)
            return false;
        await SaveAsync(save, cancellationToken).ConfigureAwait(false);
        return true;
    }

    /// <summary>
    /// Looks for the word of "You again" beside the session, which does not wait for it: the texts are read
    /// through, and the word is needed only at the end. Without one the session is as it was.
    /// </summary>
    private void FindAgain(CancellationToken cancellationToken)
    {
        AgainSearch = Task.CompletedTask;
        if (mode != DailyReviewMode.Session || Day is not { Material: { HasWork: true } material } || Session is not { State.Finished: false } session
            || session.State.Steps.Any(step => step.Stage == DailyReviewStage.Mix))
            return;
        AgainSearch = Task.Run(async () =>
        {
            try
            {
                var again = await store.ReadAgainAsync(owner, material.Language, material.Day, cancellationToken).ConfigureAwait(false);
                lock (session.Sync)
                    session.Again = again;
            }
            catch (Exception ex)
            {
                AgainFailure = ex is OperationCanceledException ? null : ex;
            }
        }, CancellationToken.None);
    }

    /// <summary>The search for the word of "You again", for tests to wait for.</summary>
    internal Task AgainSearch { get; private set; } = Task.CompletedTask;

    /// <summary>Why no word was looked through for "You again", for the client's log.</summary>
    public Exception? AgainFailure { get; private set; }

    /// <summary>
    /// A place's sentence in the learner's own language, asked for as Reading asks for it. Changes nothing;
    /// null when none can be had.
    /// </summary>
    public async Task<string?> TranslatePlaceAsync(DailyReviewStep step, int place, CancellationToken cancellationToken)
    {
        if (!step.IsAgain || place < 0 || place >= step.Places.Length)
            return null;
        var material = Day!.Material;
        string[] sentences = [step.Places[place].Sentence];
        try
        {
            var reply = await help.TranslateAsync(owner, ReadingText.TranslationPrompt(sentences, material.Language, material.NativeLanguage),
                cancellationToken).ConfigureAwait(false);
            return ReadingText.MatchTranslations([0], sentences, reply).GetValueOrDefault(0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            GradeFailure = ex;
            return null;
        }
    }

    /// <summary>
    /// Keeps what is typed when the learner leaves, and sends what could not be saved. A session nothing
    /// happened in is not written: another device may have gone on with it since.
    /// </summary>
    public Task<bool> KeepAsync(CancellationToken cancellationToken = default) =>
        Session is { Current: not null } session && !ReferenceEquals(session.State, _kept)
            ? ApplyAsync(_ => true, cancellationToken) : FlushAsync(cancellationToken);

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
        var word = new VocabularyWord
        {
            Id = step.WordId, TargetLanguageTerm = step.Word, NativeLanguageTerm = step.Meaning, Language = material.Language, UserProfileId = owner,
        };
        for (var again = true; ; again = false)
        {
            try
            {
                return await help.GradeAsync(owner, sentence, word, material.Language, material.NativeLanguage, cancellationToken).ConfigureAwait(false);
            }
            // The model now and then answers with JSON that cannot be read; asked again, it does not.
            catch (Exception ex) when (again && ex is HttpRequestException { StatusCode: >= System.Net.HttpStatusCode.InternalServerError }
                or System.Text.Json.JsonException)
            {
                GradeFailure = ex;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                GradeFailure = ex;
                return DailyReviewSentenceGrade.Unavailable;
            }
        }
    }

    /// <summary>Why the last sentence was not graded, for the client's log.</summary>
    public Exception? GradeFailure { get; private set; }

    public Task<bool> ApplyGradeAsync(string stepId, string sentence, DailyReviewSentenceGrade grade, int responseTimeMs,
        CancellationToken cancellationToken = default) =>
        ApplyAsync(session => session.Current?.Id == stepId
            && session.Sentence(sentence, grade.UsedRight, grade.Feedback, grade.Model, responseTimeMs, UtcNow, grade.Unrecognized), cancellationToken);

    /// <summary>
    /// Whether to send a Korean sentence back because the word is not in it, in any form: that is
    /// no miss. Only once for a sentence, since a rare form may go unrecognized; checked again
    /// unchanged, it goes to the grader. Other languages always go to the grader, which knows their forms.
    /// </summary>
    public bool SendsBack(DailyReviewStep step, string sentence)
    {
        sentence = sentence.Trim();
        if (!step.Word.Any(DailyReviewSentenceGrade.IsHangul) || sentence == _sentBack || UsesWord(step, sentence))
            return false;
        _sentBack = sentence;
        return true;
    }

    /// <summary>The same for a language whose forms only the grader knows, once it has answered: a second time it counts.</summary>
    public bool SendsBack(DailyReviewSentenceGrade grade, string sentence)
    {
        sentence = sentence.Trim();
        if (!grade.WordMissing || sentence == _sentBack)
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

    /// <summary>
    /// The finish screen of the session just finished. A word that changes the same way is left out when
    /// the learner's words cannot be read; the rest does not need them.
    /// </summary>
    public async Task<DailyReviewFinish?> FinishAsync(DailyReviewText text, CancellationToken cancellationToken = default)
    {
        if (Session is not { State.Finished: true } session || Day is null)
            return null;
        IReadOnlyList<DailyReviewWordFacts> known = [];
        try
        {
            if (session.Words.Any(word => word.Target.Any(DailyReviewSentenceGrade.IsHangul)))
                known = await store.ReadKnownVerbsAsync(owner, Day.Material.Language, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException || ex.InnerException is System.Data.Common.DbException)
        {
            GradeFailure = ex;
        }
        return DailyReviewFinishing.Make(text, session, known);
    }

    /// <summary>
    /// The finish screen's lines about today: those kept with the session, or ones AI writes now from its
    /// facts. The rules' own (null when they have none) when AI has nothing usable. Saves nothing, so it can
    /// run beside a save; the caller hands the lines to <see cref="KeepNoteAsync"/>.
    /// </summary>
    public async Task<string?> WriteNoteAsync(DailyReviewFinish finish, DailyReviewText text, CancellationToken cancellationToken)
    {
        if (Session is not { } session || Day is null)
            return finish.Feedback;
        if (session.State.Note is { Length: > 0 } kept)
            return kept;
        var language = text["DailyReview_NoteLanguage"];
        try
        {
            var written = DailyReviewNotes.Read(await help.WriteNoteAsync(owner,
                DailyReviewNotes.Prompt(finish.Facts, Day.Material.Language, language), cancellationToken).ConfigureAwait(false),
                finish, noteIsKorean: language == "Korean", Day.Material.Language);
            return written ?? finish.Feedback;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            GradeFailure = ex;
            return finish.Feedback;
        }
    }

    /// <summary>Keeps the lines AI wrote with the session, so they are the same when it is opened again. False when there is nothing to keep.</summary>
    public async Task<bool> KeepNoteAsync(DailyReviewFinish finish, string? note, CancellationToken cancellationToken) =>
        note is { Length: > 0 } && note != finish.Feedback && await ApplyAsync(session => session.SetNote(note), cancellationToken).ConfigureAwait(false);

    private async Task SaveAsync(DailyReviewSave save, CancellationToken cancellationToken)
    {
        _kept = save.State;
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
                if (!await store.SaveAsync(owner, _unsaved[0], UtcNow, cancellationToken).ConfigureAwait(false))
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
