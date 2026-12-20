namespace SentenceStudio.Services;

public static class VocabularyProgressRules
{
    /// <summary>
    /// The words of an AI grading response that are in the learner's vocabulary, each with the
    /// attempt that scores it, in the response's order. Every client's progress service scores
    /// exactly these.
    /// </summary>
    public static List<(VocabularyWord Word, VocabularyAttempt Attempt, VocabularyAnalysis Analysis)> MatchGradedVocabulary(
        List<VocabularyAnalysis>? vocabularyAnalysis,
        List<VocabularyWord> userVocabulary,
        string userId,
        string activity,
        float difficultyWeight,
        float? penaltyOverride)
    {
        var matches = new List<(VocabularyWord, VocabularyAttempt, VocabularyAnalysis)>();
        if (vocabularyAnalysis == null || !vocabularyAnalysis.Any())
            return matches;

        // Deduplicate by DictionaryForm — first occurrence wins. A form is compared without
        // the white space around it, so the same form given twice, once with a trailing
        // space, is still one attempt.
        var deduplicated = vocabularyAnalysis
            .Where(v => !string.IsNullOrWhiteSpace(v.DictionaryForm))
            .DistinctBy(v => v.DictionaryForm.Trim())
            .ToList();

        foreach (var vocabItem in deduplicated)
        {
            // A word saved before issue 357 can hold a line break after its term or a space
            // before it, and the grader names the clean form (issue 483). The word stored
            // exactly as the grader wrote it is taken first, as it always was; failing that,
            // the one whose term is the same once both lose their surrounding white space.
            // Neither stored value is changed, and a word with no term matches nothing.
            var dictionaryForm = vocabItem.DictionaryForm.Trim();
            var matched = userVocabulary.FirstOrDefault(v =>
                    string.Equals(v.TargetLanguageTerm, vocabItem.DictionaryForm, StringComparison.OrdinalIgnoreCase))
                ?? userVocabulary.FirstOrDefault(v =>
                    string.Equals(v.TargetLanguageTerm?.Trim(), dictionaryForm, StringComparison.OrdinalIgnoreCase));

            if (matched == null)
                continue;

            matches.Add((matched, new VocabularyAttempt
            {
                VocabularyWordId = matched.Id,
                UserId = userId,
                Activity = activity,
                InputMode = InputMode.Text.ToString(),
                WasCorrect = vocabItem.UsageCorrect,
                DifficultyWeight = difficultyWeight,
                PenaltyOverride = penaltyOverride,
                ContextType = "Application",
                UserInput = vocabItem.UsedForm ?? dictionaryForm,
                ExpectedAnswer = dictionaryForm
            }, vocabItem));
        }
        return matches;
    }

    /// <summary>
    /// Helper method to calculate difficulty weight for legacy calls
    /// </summary>
    public static float CalculateLegacyDifficultyWeight(InputMode inputMode)
    {
        return inputMode switch
        {
            InputMode.MultipleChoice => 0.8f, // Multiple choice is easier
            InputMode.Text => 1.2f,           // Text entry is harder
            _ => 1.0f
        };
    }

    /// <summary>Updates exposure metadata without changing practice or mastery.</summary>
    public static void ApplyPassiveExposure(VocabularyProgress progress, DateTime exposedAt)
    {
        ArgumentNullException.ThrowIfNull(progress);
        progress.LastExposedAt = exposedAt;
        progress.ExposureCount++;
        progress.UpdatedAt = exposedAt;
    }

    /// <summary>Creates an exposure-only context without crediting a child attempt.</summary>
    public static VocabularyLearningContext CreatePassiveExposureContext(
        string vocabularyProgressId, string activity, DateTime exposedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vocabularyProgressId);
        return new VocabularyLearningContext
        {
            VocabularyProgressId = vocabularyProgressId,
            Activity = activity,
            InputMode = "Passive",
            WasCorrect = true,
            DifficultyScore = 0f,
            ContextType = "Exposure",
            LearnedAt = exposedAt
        };
    }

    /// <summary>Returns the source activity tag for direct phrase/sentence constituents.</summary>
    public static string? CreateConstituentCascadeActivity(
        LexicalUnitType lexicalUnitType, VocabularyAttempt attempt)
    {
        ArgumentNullException.ThrowIfNull(attempt);
        return lexicalUnitType is LexicalUnitType.Phrase or LexicalUnitType.Sentence
            ? $"PhraseCascade:{attempt.Activity}{(attempt.WasCorrect ? "" : ":Incorrect")}"
            : null;
    }

    /// <summary>
    /// Builds the same detailed attempt context for both the source service
    /// and transactional native scoring. The caller persists it with progress.
    /// </summary>
    public static VocabularyLearningContext CreateLearningContext(
        string vocabularyProgressId, VocabularyAttempt attempt, DateTime learnedAt)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(vocabularyProgressId);
        ArgumentNullException.ThrowIfNull(attempt);

        return new VocabularyLearningContext
        {
            VocabularyProgressId = vocabularyProgressId,
            Activity = attempt.Activity,
            InputMode = attempt.InputMode,
            LearningResourceId = attempt.LearningResourceId,
            WasCorrect = attempt.WasCorrect,
            DifficultyScore = attempt.DifficultyWeight,
            ResponseTimeMs = attempt.ResponseTimeMs,
            UserConfidence = attempt.UserConfidence,
            ContextType = attempt.ContextType,
            UserInput = attempt.UserInput,
            ExpectedAnswer = attempt.ExpectedAnswer,
            LearnedAt = learnedAt,
            // Legacy field
            CorrectAnswersInContext = attempt.WasCorrect ? 1 : 0
        };
    }

    /// <summary>
    /// A learner's first progress row for a word, before its first scored attempt: the same
    /// starting values wherever one is made (the native quiz commit, the device sync's answer
    /// on the server, the device data layer).
    /// </summary>
    public static VocabularyProgress CreateNewProgress(string userId, string wordId, DateTime now) => new()
    {
        UserId = userId,
        VocabularyWordId = wordId,
        FirstSeenAt = now,
        LastPracticedAt = now,
        CreatedAt = now,
        UpdatedAt = now,
#pragma warning disable CS0618
        CurrentPhase = LearningPhase.Recognition,
#pragma warning restore CS0618
        ReviewInterval = 1,
        EaseFactor = 2.5f
    };

    /// <summary>
    /// The score change of one attempt, including legacy phase fields and quiz demonstration
    /// counts, with no mark and no mode: what merges and replays apply.
    /// </summary>
    public static void ReplayAttemptScoring(
        VocabularyProgress progress, VocabularyAttempt attempt, DateTime scoredAt)
    {
        ArgumentNullException.ThrowIfNull(progress);
        ArgumentNullException.ThrowIfNull(attempt);

        VocabularyMasteryCalculator.ApplyAttempt(progress, attempt, scoredAt);
#pragma warning disable CS0618
        UpdatePhaseMetrics(progress, attempt);
        UpdateLegacyFields(progress, attempt);
#pragma warning restore CS0618
        UpdateQuizDemonstrationCounters(progress, attempt);
    }

    /// <summary>
    /// A live answer: the score (<see cref="ReplayAttemptScoring"/>), then the Learner-led stamp
    /// that keeps a Known word Known (<see cref="VocabularyKnownMarks.AfterLiveAttempt"/>). Every
    /// live scoring path calls this with the learner's own mode. Persistence and phrase cascade
    /// remain the caller's responsibility.
    /// </summary>
    public static void ApplyAttemptScoring(
        VocabularyProgress progress, VocabularyAttempt attempt, DateTime scoredAt, LearningMode mode)
    {
        ArgumentNullException.ThrowIfNull(progress);
        var wasKnown = VocabularyKnownRule.IsKnown(progress, mode);
        ReplayAttemptScoring(progress, attempt, scoredAt);
        VocabularyKnownMarks.AfterLiveAttempt(progress, wasKnown, mode, scoredAt);
    }

    internal static void UpdateQuizDemonstrationCounters(VocabularyProgress progress, VocabularyAttempt attempt)
    {
        if (!attempt.WasCorrect || attempt.Activity != VocabularyQuizActivity)
            return;

        if (attempt.InputMode == "MultipleChoice")
            progress.QuizRecognitionDemonstrations++;
        else if (attempt.InputMode == "Text" || attempt.InputMode == "TextEntry")
            progress.QuizProductionDemonstrations++;
    }

    internal static void UpdateLegacyFields(VocabularyProgress progress, VocabularyAttempt attempt)
    {
        // LEGACY: Update old fields for backward compatibility during migration
#pragma warning disable CS0618
        if (attempt.InputMode == "MultipleChoice")
        {
            if (attempt.WasCorrect)
            {
                progress.MultipleChoiceCorrect++;
            }
        }
        else if (attempt.InputMode == "Text" || attempt.InputMode == "TextEntry")
        {
            if (attempt.WasCorrect)
            {
                progress.TextEntryCorrect++;
            }
        }

        // Update promoted status based on MasteryScore (new logic)
        progress.IsPromoted = progress.MasteryScore >= 0.50f;

        // Update completed status based on IsKnown (new logic)
        progress.IsCompleted = VocabularyKnownRule.IsKnownByScore(progress);
#pragma warning restore CS0618
    }

    internal static void UpdatePhaseMetrics(VocabularyProgress progress, VocabularyAttempt attempt)
    {
        // LEGACY: Keep updating old phase metrics during migration period
#pragma warning disable CS0618
        switch (attempt.Phase)
        {
            case LearningPhase.Recognition:
                progress.RecognitionAttempts++;
                if (attempt.WasCorrect) progress.RecognitionCorrect++;
                break;
            case LearningPhase.Production:
                progress.ProductionAttempts++;
                if (attempt.WasCorrect) progress.ProductionCorrect++;
                break;
            case LearningPhase.Application:
                progress.ApplicationAttempts++;
                if (attempt.WasCorrect) progress.ApplicationCorrect++;
                break;
        }
#pragma warning restore CS0618
    }

    internal const string VocabularyQuizActivity = "VocabularyQuiz";
}
