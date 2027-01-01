using System.Collections.Immutable;
using System.Security.Cryptography;
using System.Text;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Services.DailyReview;

/// <summary>
/// What has to be saved in one transaction: the session as it is now, and the answer and visit
/// that going on from a step made, if any.
/// </summary>
public sealed record DailyReviewSave(DailyReviewState State, DailyReviewAnswer? Answer = null, DailyReviewWord? Word = null);

/// <summary>Where the learner is, for the progress line: each stage's share done, and the words of this one.</summary>
public sealed record DailyReviewProgress(
    ImmutableArray<(DailyReviewStage Stage, double Fraction)> Stages, DailyReviewStage Current, int Word, int Words);

/// <summary>
/// One Daily Review session or quick pass (docs/daily-review-plan.md, section 4): what to ask, what
/// an answer does, and what each word's next visit is. It holds no database, clock or screen;
/// every client drives the same one. Nothing here changes a word's score.
/// </summary>
public sealed class DailyReviewSession
{
    private readonly DailyReviewMaterial _material;

    private DailyReviewSession(DailyReviewMaterial material, DailyReviewState state)
    {
        _material = material;
        State = state;
    }

    public DailyReviewState State { get; private set; }

    /// <summary>
    /// Held by each change: typing does not wait for the client's own lock, and a phrase written in the
    /// background can arrive at the same moment. Without it one of the two would be lost.
    /// </summary>
    internal object Sync { get; } = new();

    /// <summary>The word for "You again", once the client found one: it ends the mix.</summary>
    public DailyReviewAgain? Again { get; set; }

    /// <summary>The places of "You again" are on screen, and its sentence is not asked for yet.</summary>
    public bool ShowsPlaces => Current is { IsAgain: true } && Answer is { Verdict: DailyReviewVerdict.None, PlacesSeen: false };

    /// <summary>"Use it in a sentence".</summary>
    public bool UseInSentence()
    {
        if (!ShowsPlaces)
            return false;
        State = State with { Answer = Answer with { PlacesSeen = true } };
        return true;
    }

    /// <summary>
    /// "Later": goes on without asking, and keeps an answer that says so, which rests the word
    /// (<see cref="DailyReviewAgainRules.LeavesOut"/>).
    /// </summary>
    public DailyReviewSave? Later(DateTime nowUtc)
    {
        if (!ShowsPlaces || Current is not { } step)
            return null;
        var answer = AnswerRow(step, nowUtc);
        if (answer is not null)
            answer.Step = DailyReviewAgainRules.LaterStep;
        State = State with { Index = State.Index + 1, Answer = new() };
        State = State with { Finished = State.Index >= State.Steps.Length };
        return new(State, answer);
    }

    /// <summary>Keeps a place's sentence in the learner's own language, once it was asked for.</summary>
    public bool SetPlaceMeaning(string stepId, int place, string? meaning)
    {
        if (Current is not { IsAgain: true } step || step.Id != stepId || place < 0 || place >= step.Places.Length || string.IsNullOrWhiteSpace(meaning))
            return false;
        State = State with
        {
            Steps = State.Steps.SetItem(State.Index, step with { Places = step.Places.SetItem(place, step.Places[place] with { Meaning = meaning.Trim() }) }),
        };
        return true;
    }

    /// <summary>The step on screen; null before the start and after the finish.</summary>
    public DailyReviewStep? Current =>
        State is { Started: true, Finished: false } && State.Index < State.Steps.Length ? State.Steps[State.Index] : null;

    public DailyReviewAnswerState Answer => State.Answer;

    /// <summary>The session as it is, with nothing answered: a swap, the start, an answer not gone on from.</summary>
    public DailyReviewSave Save() => new(State);

    /// <summary>The day's session, not started: returning words, the pick, and what it can be swapped for.</summary>
    public static DailyReviewSession Create(DailyReviewMaterial material) => new(material, new()
    {
        UserId = material.UserId,
        Day = DailyReviewRules.DayKey(material.Day),
        Language = material.Language,
        SourceDay = material.SourceDay is { } source ? DailyReviewRules.DayKey(source) : null,
        ReturningCount = material.Returning.Length,
        Candidates = [.. material.Candidates.Take(DailyReviewRules.CandidateCount)
            .Select(word => new DailyReviewCandidate(word.WordId, word.Target, word.Meaning, word.Misses))],
        PickWordId = material.HasPlannedPick ? material.Candidates[0].WordId : null,
    });

    /// <summary>A pass over today's misses: one question each, no visits and no picks.</summary>
    public static DailyReviewSession CreateQuickPass(DailyReviewMaterial material) => new(material, new()
    {
        UserId = material.UserId,
        Day = DailyReviewRules.DayKey(material.Day),
        Language = material.Language,
        IsQuickPass = true,
        Started = true,
        Steps = [.. DailyReviewSteps.Mix(material, material.TodaysMisses.Take(DailyReviewRules.QuickPassWords), DailyReviewStage.QuickPass)],
    });

    /// <summary>
    /// Conjugation on its own: verbs and adjectives from the learner's words, their forms recognized
    /// and then made. Words coming back in Daily Review are left out, so none is named before it is
    /// recalled. Null when there is no word whose forms the rules are sure of.
    /// </summary>
    public static DailyReviewSession? CreateConjugation(DailyReviewMaterial material, int round)
    {
        var returning = material.Returning.Select(word => word.WordId).ToHashSet(StringComparer.Ordinal);
        var steps = DailyReviewSteps.ConjugationRound(material,
            [.. material.Pool.Where(word => !returning.Contains(word.WordId))], round).ToImmutableArray();
        return steps.IsEmpty ? null : new(material, new()
        {
            UserId = material.UserId,
            Day = DailyReviewRules.DayKey(material.Day),
            Language = material.Language,
            IsConjugation = true,
            Started = true,
            Steps = steps,
        });
    }

    /// <summary>A saved session taken up again, on this device or another.</summary>
    public static DailyReviewSession Resume(DailyReviewMaterial material, DailyReviewState state) => new(material, state);

    /// <summary>
    /// Whether another candidate can still take the new word's place: before the start, and at the
    /// word's first question until it is answered.
    /// </summary>
    public bool CanSwap => State.PickWordId is { } pick && State.Candidates.Any(word => word.WordId != pick && Word(word.WordId) is not null)
        && (!State.Started || Current is { Stage: DailyReviewStage.New } step && step.WordId == pick && Answer.Verdict == DailyReviewVerdict.None
            && (State.Index == 0 || State.Steps[State.Index - 1].WordId != pick));

    /// <summary>Works on another of the candidates instead, while <see cref="CanSwap"/>.</summary>
    public bool Swap(string wordId)
    {
        if (!CanSwap || wordId == State.PickWordId || State.Candidates.All(word => word.WordId != wordId) || Word(wordId) is not { } word)
            return false;
        State = State with { PickWordId = wordId };
        if (State.Started)
            State = State with
            {
                Answer = new(), Steps = [.. State.Steps.Take(State.Index), .. DailyReviewSteps.Turn(_material, word), .. Offer(word)],
            };
        return true;
    }

    /// <summary>How the first returning word is asked about; null when none returns.</summary>
    public DailyReviewStepKind? FirstReturning => _material.Returning.IsEmpty ? null : DailyReviewSteps.FirstOf(_material, _material.Returning[0]);

    /// <summary>Every returning word was missed last time, so only the missed parts are repeated.</summary>
    public bool OnlyRepeats => !_material.Returning.IsEmpty && _material.Returning.All(word => word.Row?.MissedStep is { Length: > 0 });

    /// <summary>
    /// The words of the session with what the store knows of them, in the order they came up. Not that of
    /// "You again", which has no visits for the finish screen to tell of.
    /// </summary>
    public ImmutableArray<DailyReviewWordInfo> Words => [.. State.Steps.Where(step => !step.IsAgain).Select(step => step.WordId).Where(id => id.Length > 0)
        .Distinct(StringComparer.Ordinal).Select(id => _material.Returning.Concat(_material.Candidates).Concat(_material.TodaysMisses)
            .Concat(_material.Pool).FirstOrDefault(word => word.WordId == id)).OfType<DailyReviewWordInfo>()];

    /// <summary>Keeps the finish screen's note, so it is the same when the screen is opened again.</summary>
    public bool SetNote(string note)
    {
        if (!State.Finished || State.Note is not null || string.IsNullOrWhiteSpace(note))
            return false;
        State = State with { Note = note.Trim() };
        return true;
    }

    public bool Begin()
    {
        if (State.Started)
            return false;
        var steps = _material.Returning.SelectMany(word => DailyReviewSteps.Visit(_material, word)).ToList();
        if (Word(State.PickWordId) is { } pick)
            steps.AddRange(DailyReviewSteps.Turn(_material, pick));
        if (steps.Count == 0 && State.Candidates.IsEmpty)
            return false;
        State = State with { Started = true, Steps = [.. steps, .. Offer(Word(State.PickWordId))] };
        if (Current is null)
            State = State with { Steps = [.. State.Steps, .. MixSteps()] };
        return true;
    }

    /// <summary>Keeps what is being typed. Not a save on its own; it goes with the next one, or on leaving.</summary>
    public void SetDraft(string? text)
    {
        lock (Sync)
            if (Current is not null && Answer.Draft != (text ?? string.Empty))
                State = State with { Answer = Answer with { Draft = text ?? string.Empty } };
    }

    /// <summary>A typed answer to <see cref="DailyReviewStepKind.Recall"/> or <see cref="DailyReviewStepKind.TypeForm"/>, or its retyping.</summary>
    public bool Type(string input, int responseTimeMs, DateTime nowUtc)
    {
        if (Current is not { Kind: DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm } step
            || string.IsNullOrWhiteSpace(input))
            return false;
        var right = IsRight(step, input, again: Answer.Verdict != DailyReviewVerdict.None);
        if (Answer.Verdict == DailyReviewVerdict.None)
        {
            Judge(right, input.Trim(), [], responseTimeMs, nowUtc);
            State = State with { Answer = Answer with { MustRetype = !right } };
            return true;
        }
        if (!Answer.MustRetype || !right)
            return false;
        State = State with { Answer = Answer with { MustRetype = false } };
        return true;
    }

    public bool Choose(int option, int responseTimeMs, DateTime nowUtc)
    {
        if (Current is not { } step || !IsChoice(step.Kind) || Answer.Verdict != DailyReviewVerdict.None
            || option < 0 || option >= step.Options.Length)
            return false;
        Judge(step.Options[option].IsRight, step.Options[option].Text, [option], responseTimeMs, nowUtc);
        return true;
    }

    /// <summary>Marks or unmarks a form tile; kept in the session, so a turn of the phone loses nothing.</summary>
    public bool Toggle(int option)
    {
        if (Current is not { Kind: DailyReviewStepKind.SpotForms } step || Answer.Verdict != DailyReviewVerdict.None
            || option < 0 || option >= step.Options.Length)
            return false;
        State = State with
        {
            Answer = Answer with { Chosen = Answer.Chosen.Contains(option) ? Answer.Chosen.Remove(option) : [.. Answer.Chosen.Add(option).Order()] },
        };
        return true;
    }

    public bool CheckForms(int responseTimeMs, DateTime nowUtc)
    {
        if (Current is not { Kind: DailyReviewStepKind.SpotForms } step || Answer.Verdict != DailyReviewVerdict.None
            || Answer.Chosen.IsEmpty)
            return false;
        var right = step.Options.Select((option, index) => option.IsRight == Answer.Chosen.Contains(index)).All(same => same);
        Judge(right, string.Join(", ", Answer.Chosen.Select(index => step.Options[index].Text)), Answer.Chosen, responseTimeMs, nowUtc);
        return true;
    }

    /// <summary>"I don't know" is a miss.</summary>
    public bool DontKnow(int responseTimeMs, DateTime nowUtc)
    {
        if (Current is not { } step || Answer.Verdict != DailyReviewVerdict.None
            || step.Kind is DailyReviewStepKind.WhatChanged or DailyReviewStepKind.Offer or DailyReviewStepKind.Say || ShowsPlaces)
            return false;
        Judge(false, string.Empty, [], responseTimeMs, nowUtc);
        State = State with { Answer = Answer with { MustRetype = step.Kind is DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm } };
        return true;
    }

    /// <summary>"I was correct", offered after a typed answer was marked wrong, as in the quiz.</summary>
    public bool CanOverride => Current is { Kind: DailyReviewStepKind.Recall }
        && Answer is { Verdict: DailyReviewVerdict.Wrong, Input.Length: > 0, Overridden: false };

    public bool Override()
    {
        if (!CanOverride)
            return false;
        State = State with
        {
            Answer = Answer with { Verdict = DailyReviewVerdict.Right, Overridden = true, MustRetype = false },
            Missed = State.Missed.Remove(new(Current!.WordId, Current.Kind)),
        };
        return true;
    }

    /// <summary>
    /// The grader's word on a sentence. <paramref name="usedRight"/> null means it could not be
    /// graded: the learner goes on, and nothing is counted.
    /// </summary>
    public bool Sentence(string sentence, bool? usedRight, string? feedback, string? model, int responseTimeMs, DateTime nowUtc,
        bool unrecognized = false)
    {
        if (Current is not { Kind: DailyReviewStepKind.Sentence } || Answer.Verdict != DailyReviewVerdict.None || ShowsPlaces
            || string.IsNullOrWhiteSpace(sentence))
            return false;
        if (usedRight is { } right)
            Judge(right, sentence.Trim(), [], responseTimeMs, nowUtc);
        else
            State = State with
            {
                Answer = new() { Verdict = DailyReviewVerdict.NotJudged, Input = sentence.Trim(), ResponseTimeMs = responseTimeMs, AnsweredAt = nowUtc },
            };
        State = State with { Answer = Answer with { Feedback = feedback, Model = model, Unrecognized = unrecognized } };
        return true;
    }

    /// <summary>Gives a word with no saved example the phrase it is said in.</summary>
    public bool SetPhrase(string stepId, string phrase, string? meaning)
    {
        var index = -1;
        for (var i = 0; i < State.Steps.Length && index < 0; i++)
            if (State.Steps[i].Id == stepId && State.Steps[i].Kind == DailyReviewStepKind.Say)
                index = i;
        if (index < 0 || string.IsNullOrWhiteSpace(phrase))
            return false;
        State = State with
        {
            Steps = State.Steps.SetItem(index, State.Steps[index] with { Prompt = phrase.Trim(), PromptMeaning = meaning?.Trim(), Answers = [] }),
        };
        return true;
    }

    /// <summary>The words still to choose from on the offer.</summary>
    public ImmutableArray<DailyReviewCandidate> CanAdd =>
        [.. State.Candidates.Where(word => word.WordId != State.PickWordId && !State.AddedWordIds.Contains(word.WordId)
            && Word(word.WordId) is not null)];

    /// <summary>From the offer: works on one more word now.</summary>
    public bool Add(string wordId)
    {
        if (Current is not { Kind: DailyReviewStepKind.Offer } || CanAdd.All(word => word.WordId != wordId)
            || Word(wordId) is not { } word)
            return false;
        State = State with { AddedWordIds = State.AddedWordIds.Add(wordId) };
        State = State with
        {
            Index = State.Index + 1,
            Answer = new(),
            Steps = [.. State.Steps.Take(State.Index + 1), .. DailyReviewSteps.Turn(_material, word), .. Offer(word)],
        };
        return true;
    }

    public bool CanGoOn => Current is { } step && (step.Kind is DailyReviewStepKind.WhatChanged or DailyReviewStepKind.Offer or DailyReviewStepKind.Say
        || Answer.Verdict != DailyReviewVerdict.None && !Answer.MustRetype);

    /// <summary>
    /// Goes to the next step. The answer is final now, so this is when it is written; a word's last
    /// step (the mix aside) also settles its next visit.
    /// </summary>
    public DailyReviewSave? Next(DateTime nowUtc)
    {
        if (!CanGoOn || Current is not { } step)
            return null;
        var answer = State.IsConjugation ? null : AnswerRow(step, nowUtc);
        if (Answer.Verdict != DailyReviewVerdict.None)
            State = State with
            {
                Given = State.Given.Add(new(step.Id, step.WordId, step.Kind, step.Stage, Answer.Verdict, Answer.Input,
                    step.Answers.IsEmpty ? string.Join(", ", step.Options.Where(option => option.IsRight).Select(option => option.Text))
                        : DailyReviewText.Nearest(step, Answer.Input), Answer.ResponseTimeMs, Answer.Overridden)),
            };
        var steps = State.Steps;
        if (step.Kind == DailyReviewStepKind.MeaningForm && Answer.Verdict == DailyReviewVerdict.Wrong && Word(step.WordId) is { } word)
            steps = steps.InsertRange(State.Index + 1, DailyReviewSteps.Forms(_material, word, step.Stage));
        State = State with { Steps = steps };
        var settled = Settle(step, nowUtc);
        State = State with { Index = State.Index + 1, Answer = new() };
        if (State.Index >= State.Steps.Length && step.Stage is (DailyReviewStage.Returning or DailyReviewStage.New))
            State = State with { Steps = [.. State.Steps, .. MixSteps()] };
        if (State.Index >= State.Steps.Length)
            State = State with { Finished = true };
        return new(State, answer, settled);
    }

    public DailyReviewProgress Progress
    {
        get
        {
            DailyReviewStage? only = State.IsQuickPass ? DailyReviewStage.QuickPass : State.IsConjugation ? DailyReviewStage.Forms : null;
            var current = Current?.Stage ?? only ?? DailyReviewStage.Mix;
            DailyReviewStage[] order = only is { } single ? [single]
                : [.. new[] { DailyReviewStage.Returning, DailyReviewStage.New }.Where(stage => State.Steps.Any(step => step.Stage == stage)), DailyReviewStage.Mix];
            double Share(DailyReviewStage stage)
            {
                var indexes = Enumerable.Range(0, State.Steps.Length).Where(i => State.Steps[i].Stage == stage).ToArray();
                return State.Finished || stage < current ? 1 : stage > current || indexes.Length == 0 ? 0
                    : (double)indexes.Count(i => i < State.Index) / indexes.Length;
            }
            var words = State.Steps.Where(step => step.Stage == current && step.WordId.Length > 0).Select(step => step.WordId).Distinct().ToList();
            return new([.. order.Select(stage => (stage, Share(stage)))], current,
                Current is { WordId.Length: > 0 } step ? words.IndexOf(step.WordId) + 1 : words.Count, words.Count);
        }
    }

    private static bool IsChoice(DailyReviewStepKind kind) => kind is DailyReviewStepKind.Meaning
        or DailyReviewStepKind.MeaningForm or DailyReviewStepKind.MixMeaning or DailyReviewStepKind.MixWord;

    /// <summary>A word is graded as the quiz grades it; a form has to be exact.</summary>
    private bool IsRight(DailyReviewStep step, string input, bool again) => step.Kind == DailyReviewStepKind.TypeForm
        ? step.Answers.Any(answer => Bare(answer) == Bare(input))
        : step.Answers.Any(answer => Bare(answer) == Bare(input))
            // Written again after a miss, a German word needs its article: that may be what was missed.
            || (again && GermanAnswerMatcher.Applies(_material.Language) ? GermanAnswerMatcher.IsWrittenRight(input, step.Answers[0]) : VocabQuizSourcePolicy.EvaluateAnswer("Text", input, step.Answers[0], _material.Language,
                _material.Pool.Where(word => word.WordId != step.WordId).Select(word => word.Target)).IsCorrect);

    private static string Bare(string text) =>
        string.Concat(text.Normalize(NormalizationForm.FormC).Where(char.IsLetterOrDigit)).ToLowerInvariant();

    private void Judge(bool right, string input, ImmutableArray<int> chosen, int responseTimeMs, DateTime nowUtc)
    {
        State = State with
        {
            Answer = new()
            {
                Verdict = right ? DailyReviewVerdict.Right : DailyReviewVerdict.Wrong, Input = input, Chosen = chosen,
                ResponseTimeMs = Math.Max(0, responseTimeMs), AnsweredAt = nowUtc,
            },
        };
        var missed = new DailyReviewMissed(Current!.WordId, Current.Kind);
        if (!right && !State.Missed.Contains(missed))
            State = State with { Missed = State.Missed.Add(missed) };
    }

    /// <summary>The offer to add a word, after <paramref name="done"/> (null after returning words alone).</summary>
    private IEnumerable<DailyReviewStep> Offer(DailyReviewWordInfo? done) => CanAdd.IsEmpty ? []
        : [new DailyReviewStep
        {
            Id = $"offer:{State.AddedWordIds.Length}", Kind = DailyReviewStepKind.Offer, Stage = DailyReviewStage.New, Word = done?.Target ?? string.Empty,
        }];

    private IEnumerable<DailyReviewStep> MixSteps() =>
        State.Steps.Any(step => step.Stage == DailyReviewStage.Mix) || State.IsQuickPass ? []
            : DailyReviewSteps.Mix(_material, State.Steps.Select(step => step.WordId).Where(id => id.Length > 0)
                .Distinct(StringComparer.Ordinal).Select(Word).OfType<DailyReviewWordInfo>(), DailyReviewStage.Mix, MissedForms())
                .Concat(Again is { } again && State.Steps.All(step => step.WordId != again.WordId) ? [DailyReviewSteps.Again(again)] : []);

    /// <summary>A form of each word typed wrong in this session, or not known: the first whose stem changes, else the first.</summary>
    private Dictionary<string, DailyReviewStep> MissedForms() =>
        State.Given.Where(given => given is { Kind: DailyReviewStepKind.TypeForm, Verdict: DailyReviewVerdict.Wrong })
            .Select(given => State.Steps.FirstOrDefault(step => step.Id == given.StepId)).OfType<DailyReviewStep>()
            .OrderBy(step => step.Answers[0].StartsWith(step.Word[..^1], StringComparison.Ordinal)).DistinctBy(step => step.WordId).ToDictionary(step => step.WordId, StringComparer.Ordinal);

    private DailyReviewWordInfo? Word(string? wordId) => wordId is null ? null
        : _material.Returning.Concat(_material.Candidates).FirstOrDefault(word => word.WordId == wordId);

    private DailyReviewWord? Settle(DailyReviewStep step, DateTime nowUtc)
    {
        if (step.Stage is not (DailyReviewStage.Returning or DailyReviewStage.New) || step.WordId.Length == 0
            || State.Steps.Skip(State.Index + 1).Any(later => later.WordId == step.WordId && later.Stage == step.Stage))
            return null;
        DailyReviewWord row;
        DailyReviewOutcomeKind kind;
        var (visited, missedBefore) = (false, false);
        if (step.Stage == DailyReviewStage.New)
        {
            row = DailyReviewRules.Pick(State.UserId, step.WordId, State.Language,
                DailyReviewRules.ParseDay(State.SourceDay) ?? _material.Day, _material.Day, nowUtc);
            kind = DailyReviewOutcomeKind.NewPick;
        }
        else
        {
            // Settled once: a session taken up after this was saved holds the word's outcome already.
            if (Word(step.WordId)?.Row is not { } stored || State.Outcomes.Any(outcome => outcome.WordId == step.WordId))
                return null;
            row = Copy(stored);
            missedBefore = stored.MissedStep is { Length: > 0 };
            // Visited already, in this session on another device: the word has had its visit of the day.
            visited = !DailyReviewRules.IsDue(stored, _material.Day);
            if (!visited)
                DailyReviewRules.SettleVisit(row, _material.Day,
                    [.. State.Missed.Where(missed => missed.WordId == step.WordId).Select(missed => missed.Step)], nowUtc);
            kind = row.CompletedAt is not null ? DailyReviewOutcomeKind.Done
                : row.MissedStep is not null ? DailyReviewOutcomeKind.ExtraVisit
                : row.VisitsDone == 2 ? DailyReviewOutcomeKind.LastVisit : DailyReviewOutcomeKind.NextVisit;
        }
        State = State with
        {
            Outcomes = State.Outcomes.Add(new(step.WordId, step.Word is { Length: > 0 } && Word(step.WordId) is { } word ? word.Target : step.Word,
                step.Meaning, kind, row.CompletedAt is null ? row.NextVisitOn : null, missedBefore)),
        };
        return visited ? null : row;
    }

    private DailyReviewAnswer? AnswerRow(DailyReviewStep step, DateTime nowUtc)
    {
        if (step.Kind is DailyReviewStepKind.WhatChanged or DailyReviewStepKind.Offer or DailyReviewStepKind.Say)
            return null;
        return new()
        {
            // The same answer saved twice, or by two devices in one session, is one row.
            Id = "da:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\u001f',
                State.UserId, State.Day, State.Language, State.IsQuickPass ? "quick" : "session", step.Id)))[..16]),
            UserProfileId = State.UserId,
            VocabularyWordId = step.WordId,
            DailyReviewWordId = step.Stage switch
            {
                _ when step.IsAgain => null,
                DailyReviewStage.QuickPass => null,
                DailyReviewStage.New => SyncIds.DailyReviewWord(State.UserId, step.WordId, State.Day),
                _ => Word(step.WordId)?.Row?.Id ?? SyncIds.DailyReviewWord(State.UserId, step.WordId, State.Day),
            },
            SessionDay = State.Day,
            Kind = step.Stage switch
            {
                DailyReviewStage.Returning => "visit", DailyReviewStage.New => "new", DailyReviewStage.Mix => "mix", _ => "quick",
            },
            Step = step.Kind.ToString(),
            Prompt = step.Prompt,
            ExpectedAnswer = step.Answers.IsEmpty
                ? string.Join(", ", step.Options.Where(option => option.IsRight).Select(option => option.Text)) : step.Answers[0],
            UserInput = Answer.Input.Length == 0 ? null : Answer.Input,
            WasCorrect = Answer.Verdict switch
            {
                DailyReviewVerdict.Right => true, DailyReviewVerdict.Wrong => false, _ => null,
            },
            ResponseTimeMs = Answer.ResponseTimeMs,
            AnsweredAt = Answer.AnsweredAt ?? nowUtc,
        };
    }

    private static DailyReviewWord Copy(DailyReviewWord row) => new()
    {
        Id = row.Id, UserProfileId = row.UserProfileId, VocabularyWordId = row.VocabularyWordId, Language = row.Language,
        SourceDay = row.SourceDay, PickedOn = row.PickedOn, VisitsDone = row.VisitsDone, NextVisitOn = row.NextVisitOn,
        MissedStep = row.MissedStep, CompletedAt = row.CompletedAt, CreatedAt = row.CreatedAt, UpdatedAt = row.UpdatedAt,
    };
}
