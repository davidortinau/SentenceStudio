namespace SentenceStudio.Shared.Models;

public class VocabularyQuizItem
{
    public required VocabularyWord Word { get; set; }
    public bool IsCurrent { get; set; }
    public UserActivity? UserActivity { get; set; }

    // Global progress from VocabularyProgress table (cross-activity mastery)
    public SentenceStudio.Shared.Models.VocabularyProgress? Progress { get; set; }

    // --- Session-local counters (cumulative, never reset on wrong answers) ---
    // Replace old QuizRecognitionStreak/QuizProductionStreak per spec §1.2.3
    public int SessionCorrectCount { get; set; }   // Total correct this session (any mode)
    public int SessionMCCorrect { get; set; }       // MC correct this session
    public int SessionTextCorrect { get; set; }     // Text correct this session

    // Gentle demotion flag (spec §1.2.1): wrong Text → force MC until correct MC clears it
    public bool PendingRecognitionCheck { get; set; }

    // IsKnown re-qualification tracking (spec §4.3.1): 14-day interval instead of 60
    public bool LostKnownThisSession { get; set; }

    // Legacy streaks — kept for backward compat but no longer drive mode or rotation
    [Obsolete("Replaced by SessionMCCorrect for rotation and Progress.CurrentStreak for mode selection")]
    public int QuizRecognitionStreak { get; set; } = 0;
    [Obsolete("Replaced by SessionTextCorrect for rotation")]
    public int QuizProductionStreak { get; set; } = 0;

    // Track if this is a DueOnly session
    public bool IsDueOnlySession { get; set; }

    // Daily-plan focus vocabulary is an explicit practice contract: if the plan
    // sends a new/weak word to Vocab Quiz, require persistent 3 recognition +
    // 3 production demonstrations before rotation. Already-known words skip
    // recognition and need only one production confirmation in this session.
    public bool RequiresFullSessionDemonstration { get; set; }

    private const int RequiredQuizRecognitionDemonstrations = 3;
    private const int RequiredQuizProductionDemonstrations = 3;

    public bool UseKnownWordShortcut { get; set; }
    public int RecognitionDemonstrationsBaseline { get; set; }
    public int ProductionDemonstrationsBaseline { get; set; }

    /// <summary>The learner's mode, which the Known rule needs (docs/known-words-plan.md).</summary>
    public required LearningMode LearningMode { get; init; }

    private bool MeetsKnownWordShortcutCriteria => IsKnown
        || (Progress?.CurrentStreak ?? 0f) >= 3f
        || (Progress?.MasteryScore ?? 0f) >= 0.50f;

    private bool HasKnownWordShortcut => UseKnownWordShortcut;

    public void CaptureKnownWordShortcutBaseline()
    {
        UseKnownWordShortcut = MeetsKnownWordShortcutCriteria;
        RecognitionDemonstrationsBaseline = Progress?.QuizRecognitionDemonstrations ?? 0;
        ProductionDemonstrationsBaseline = Progress?.QuizProductionDemonstrations ?? 0;
    }

    /// <summary>
    /// The learner marked the word Known (Learner-led). The session summary shows such a word
    /// as Known whatever was answered: a mark is not a wrong answer (issue 245).
    /// </summary>
    public bool MarkedKnownByLearner => LearningMode == LearningMode.LearnerLed && Progress is { } marked
        && SentenceStudio.Services.VocabularyKnownRule.IsLearnerKnownMark(marked.VerificationState);

    // Tiered rotation model (spec §1.2.2 / §1.3)
    //
    // Issue #191: Tier 2 trigger tightened from OR → AND, and demonstration
    // floor raised from (SessC≥2, ST≥1) to (SessC≥4, ST≥2). Under the old
    // OR-trigger, a fresh word's first three correct MC turns alone (streak=3)
    // dropped it from the strict Tier 3 floor into Tier 2's lenient floor,
    // and the very next Text turn satisfied (2,1) — rotating fresh words at
    // turn 4. The AND trigger keeps Tier 2 reserved for words that have BOTH
    // accumulated mid-mastery AND a real streak, and the higher floor demands
    // visible session-level demonstration. See:
    //   .squad/decisions/inbox/wash-vocab-quiz-scoring-proposal-191.md
    //   tools/quiz-rotation-sim/sim.py
    public bool ReadyToRotateOut
    {
        get
        {
            // The learner marked the word Known (docs/known-words-plan.md): it leaves the
            // session, a plan's focus session included.
            if (MarkedKnownByLearner)
                return true;

            if (RequiresFullSessionDemonstration)
            {
                if (HasKnownWordShortcut)
                {
                    return SessionTextCorrect >= 1 && !PendingRecognitionCheck;
                }

                var recognitionDemonstrations = Progress?.QuizRecognitionDemonstrations ?? 0;
                var productionDemonstrations = Progress?.QuizProductionDemonstrations ?? 0;
                var requiredSessionProduction = Math.Max(
                    1,
                    RequiredQuizProductionDemonstrations - ProductionDemonstrationsBaseline);

                return recognitionDemonstrations >= RequiredQuizRecognitionDemonstrations
                    && productionDemonstrations >= RequiredQuizProductionDemonstrations
                    && SessionTextCorrect >= requiredSessionProduction
                    && !PendingRecognitionCheck;
            }

            var mastery = Progress?.MasteryScore ?? 0f;
            var streak = Progress?.CurrentStreak ?? 0f;

            bool tieredReady;

            // Tier 1: High mastery — 1 correct text + recognition cleared (UNCHANGED)
            if (mastery >= 0.80f || streak >= 8f)
                tieredReady = SessionTextCorrect >= 1 && !PendingRecognitionCheck;
            // Tier 2: Mid mastery — must demonstrate BOTH mid-mastery AND streak,
            // then prove with 4 in-session corrects including 2 text. (#191)
            else if (mastery >= 0.50f && streak >= 3f)
                tieredReady = SessionCorrectCount >= 4 && SessionTextCorrect >= 2;
            // Tier 3: Low mastery — full 3+3 demonstration (UNCHANGED)
            else
                tieredReady = SessionMCCorrect >= 3 && SessionTextCorrect >= 3;

            // DueOnly bonus: globally known words can also rotate out
            return tieredReady || IsKnown;
        }
    }

    public string ChooseInteractionMode()
    {
        if (PendingRecognitionCheck)
            return "MultipleChoice";

        if (RequiresFullSessionDemonstration)
        {
            if (HasKnownWordShortcut)
                return "Text";

            return (Progress?.QuizRecognitionDemonstrations ?? 0) >= RequiredQuizRecognitionDemonstrations
                ? "Text"
                : "MultipleChoice";
        }

        return ((Progress?.CurrentStreak ?? 0f) >= 3f || (Progress?.MasteryScore ?? 0f) >= 0.50f)
            ? "Text"
            : "MultipleChoice";
    }

    // Streak-based computed properties
    public bool IsPromoted => Progress?.MasteryScore >= 0.50f;
    public bool IsCompleted => IsKnown;

    public const int RequiredCorrectAnswers = 3;

    public float CurrentStreak => Progress?.CurrentStreak ?? 0f;
    public int ProductionInStreak => Progress?.ProductionInStreak ?? 0;
    public float EffectiveStreak => Progress?.EffectiveStreak ?? 0f;
    public float MasteryProgress => Progress?.MasteryScore ?? 0f;

    public bool IsReadyToSkipInCurrentPhase { get; set; }
    public bool WasCorrectThisSession { get; set; }

    /// <summary>The first wrong answer to it in the round on screen (<see cref="SentenceStudio.Shared.Services.VocabQuizRound"/>).</summary>
    public VocabQuizWrongAnswer? WrongAnswer { get; set; }

    /// <summary>
    /// Apply the in-session state mutations that happen when the user marks
    /// a graded-wrong answer as correct via the "I was correct" override.
    ///
    /// Shared by VocabQuiz.razor's OverrideAsCorrect and the regression tests
    /// in VocabQuizOverrideRegressionTests so a future regression on
    /// PendingRecognitionCheck clearing is caught by the test suite, not just
    /// by Captain reporting the bug again.
    ///
    /// IMPORTANT: PendingRecognitionCheck must be cleared for BOTH modes.
    /// The wrong-text demotion to MC never should have fired once the user
    /// confirmed they were correct — leaving the flag true forces the same
    /// word back into MC on its next session appearance with a debug pane
    /// reading "Recognition check (wrong text answer earlier)". See
    /// VocabQuizOverrideRegressionTests.
    ///
    /// Does NOT touch persistence — the caller is responsible for mutating
    /// the deferred pending attempt's WasCorrect and calling the persistence
    /// service. This method only handles the in-memory session model.
    /// </summary>
    /// <param name="userMode">"MultipleChoice" or "Text" — the mode the
    /// override was issued from.</param>
    public void ApplyOverrideAsCorrect(string userMode)
    {
        SessionCorrectCount++;
        if (userMode == "MultipleChoice")
            SessionMCCorrect++;
        else
            SessionTextCorrect++;

        // Override means the user WAS correct — clear the gentle-demotion
        // flag for either mode so the same word does not cycle back as a
        // forced MC "recognition check" in the same session.
        PendingRecognitionCheck = false;
        WasCorrectThisSession = true;
        WrongAnswer = null;
    }

    // Status helpers
    public bool IsUnknown => SentenceStudio.Services.VocabularyKnownRule.IsUnknown(Progress, LearningMode);
    public bool IsLearning => SentenceStudio.Services.VocabularyKnownRule.IsLearning(Progress, LearningMode);
    public bool IsKnown => SentenceStudio.Services.VocabularyKnownRule.IsKnown(Progress, LearningMode);
    public bool IsDueForReview => Progress?.IsDueForReview ?? false;

    // LEGACY: Kept for backward compatibility but deprecated
    [Obsolete("Use CurrentStreak instead")]
    public int MultipleChoiceCorrect => Progress?.RecognitionCorrect ?? 0;
    [Obsolete("Use ProductionInStreak instead")]
    public int TextEntryCorrect => Progress?.ProductionCorrect ?? 0;
    [Obsolete("Use MasteryProgress >= 0.50 instead")]
    public bool HasConfidenceInMultipleChoice => Progress?.RecognitionAccuracy >= 0.7f;
    [Obsolete("Use MasteryProgress >= 0.50 instead")]
    public bool HasConfidenceInTextEntry => Progress?.ProductionAccuracy >= 0.7f;
    [Obsolete("Use MasteryProgress instead")]
    public float MultipleChoiceProgress => Progress?.RecognitionAccuracy ?? 0f;
    [Obsolete("Use MasteryProgress instead")]
    public float TextEntryProgress => Progress?.ProductionAccuracy ?? 0f;
}