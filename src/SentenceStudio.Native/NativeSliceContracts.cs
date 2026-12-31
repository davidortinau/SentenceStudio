using System.Collections.Immutable;
using SentenceStudio.Contracts.Plans;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

/// <summary>
/// Platform heads translate these destinations into their own navigation APIs.
/// Neither a URL nor a MAUI page is an application destination.
/// </summary>
public enum NativeDestination
{
    SignIn, Onboarding, Dashboard, TodaysPlan, VocabularyQuiz, QuizSummary,
    Resources, ResourceDetail, ResourceEdit,
    /// <summary>A registered learning activity (NativeActivityCatalog); the launch route selects the screen.</summary>
    Activity
}

public enum NativePhase { Idle, Loading, Ready, Empty, PendingSync, ResumeChoice, Feedback, Summary, Blocked, Error }

public enum NativeQuizOverlay { None, LearningDetails, FullscreenPhoto }

public static class NativeText
{
    public const string SignIn = "Login_SignIn";
    public const string InvalidCredentials = "Login_InvalidCredentials";
    public const string ConnectionError = "Login_ConnectionError";
    public const string UnexpectedError = "Login_UnexpectedError";
    public const string TooManySignInAttempts = "Login_TooManyAttempts";
    public const string SignInUnavailable = "Login_NotAvailable";
    public const string Email = "Common_Email";
    public const string Password = "Common_Password";
    public const string RememberMe = "Common_RememberMe";
    public const string ShowPassword = "Login_ShowPassword";
    public const string HidePassword = "Login_HidePassword";
    public const string ShowPasswordShort = "Login_ShowPasswordShort";
    public const string HidePasswordShort = "Login_HidePasswordShort";
    public const string Retry = "Common_Retry";
    // Common_SaveFailed carries a {0} placeholder the native heads never fill.
    public const string SaveFailed = "NativeCommon_SaveFailed";
    public const string AnswerRequired = "VocabQuiz_TypeAnswer";
    public const string CorrectionRequired = "VocabQuiz_TypeCorrect";
    public const string Today = "Dashboard_TodaysPlan";
    public const string PlanVocabTitle = "PlanItemVocabReviewTitle";
    public const string PlanVocabDescription = "PlanItemVocabReviewDesc";
    public const string NoPlan = "Dashboard_NoPlanYet";
    public const string PlanError = "Dashboard_UnableToLoadPlan";
    public const string PlanGenerationError = "Dashboard_UnableToGeneratePlan";
    public const string PlanRegeneratedSame = "Dashboard_PlanRegeneratedSame";
    public const string PlanRegeneratedChanged = "Dashboard_PlanRegeneratedChanged";
    public const string PlanNetworkError = "Dashboard_NetworkErrorTryAgain";
    /// <summary>A request was cut off (the app left the foreground, the connection dropped): not "unexpected".</summary>
    public const string ConnectionInterrupted = "NativeCommon_ConnectionInterrupted";
    /// <summary>An error no screen recognised: said plainly, with Retry, and kept as a notice in Sam.</summary>
    public const string SomethingWentWrong = "NativeCommon_SomethingWentWrong";
    public const string NumberInsightError = "NativeDashboard_NumbersUnavailable";
    public const string VocabInsightError = "NativeDashboard_VocabUnavailable";
    public const string Regenerate = "Dashboard_RegeneratePlan";
    public const string Quiz = "Activity_VocabQuiz";
    public const string QuizEmpty = "VocabQuiz_NoVocab";
    public const string QuizAllKnown = "VocabQuiz_AllVocabularyMastered";
    public const string QuizNoWordsLeft = "VocabQuiz_NoWordsLeft";
    public const string QuizFreshWords = "VocabQuiz_FreshWords";
    public const string QuizNoFreshWords = "VocabQuiz_NoFreshWords";
    public const string QuizUnavailable = "VocabQuiz_LaunchUnavailable";
    public const string CardRefused = "NativeDashboard_CardRefused";
    public const string Resume = "VocabQuiz_Resume";
    public const string StartFresh = "VocabQuiz_StartFresh";
    public const string ResumeUnavailable = "VocabQuiz_ResumeUnavailable";
    public const string QuizSummary = "VocabQuiz_SessionSummary";
    public const string QuizNext = "VocabQuiz_Next";
    public const string QuizCorrect = "Common_Correct";
    public const string QuizIncorrect = "Common_Incorrect";
    public const string QuizOverride = "VocabQuiz_IWasCorrect";
    public const string QuizPhoto = "VocabQuiz_PhotoHint";
    public const string QuizCompleteForm = "NativeVocabQuiz_FullForm";
    public const string QuizMnemonic = "NativeVocabQuiz_Mnemonic";
    public const string SentenceGradeUnavailable = "NativeVocabQuiz_SentenceGradeUnavailable";
    public const string SentenceTargetUnconfirmed = "NativeVocabQuiz_SentenceTargetUnconfirmed";
    public const string SentenceMeaningful = "NativeVocabQuiz_SentenceMeaningful";
    public const string SentenceUnclear = "NativeVocabQuiz_SentenceUnclear";
    public const string Done = "Common_Done";
}

public static class NativeAccess
{
    public const string Email = "native.auth.email";
    public const string Password = "native.auth.password";
    public const string PasswordVisibility = "native.auth.password.visibility";
    public const string RememberMe = "native.auth.remember";
    public const string SignIn = "native.auth.submit";
    public const string AuthError = "native.auth.error";
    public const string Plan = "native.dashboard.plan";
    public const string PlanCard = "native.plan.card";
    public const string QuizQuestion = "native.quiz.question";
    public const string QuizChoice = "native.quiz.choice";
    public const string QuizAnswer = "native.quiz.answer";
    public const string QuizFeedback = "native.quiz.feedback";
    public const string QuizPhoto = "native.quiz.photo";
    public const string QuizDetails = "native.quiz.details";
    public const string QuizResume = "native.quiz.resume";
    public const string QuizSummary = "native.quiz.summary";
    public const string QuizSummaryResult = "native.quiz.summary.result";
    public const string ResourcesTab = "native.tab.resources";
    public const string DashboardTab = "native.tab.dashboard";
    public const string ResourceSearch = "native.resources.search";
    public const string ResourceType = "native.resources.filter.type";
    public const string ResourceLanguage = "native.resources.filter.language";
    public const string ResourceRow = "native.resources.row";
    public const string ResourceDetail = "native.resources.detail";
    public const string ResourceTitle = "native.resources.edit.title";
    public const string ResourceDescription = "native.resources.edit.description";
    public const string ResourceTags = "native.resources.edit.tags";
    public const string ResourceSave = "native.resources.edit.save";
    public const string ResourceCancel = "native.resources.edit.cancel";
    public const string ResourceConflict = "native.resources.edit.conflict";
    public const string ResourceConflictAlert = "native.resources.edit.conflict.alert";
    public const string ResourceReload = "native.resources.edit.reload";
}

public sealed record NativeAuthState(
    NativePhase Phase,
    NativeDestination Destination,
    string? UserId = null,
    string? ErrorKey = null,
    bool HasPendingSync = false);

public enum NativeRegistrationOutcome
{
    SignedIn, ConfirmationRequired, Rejected, TransportFailure, Unavailable, Failed
}

public sealed record NativeRegistrationResult(
    NativeRegistrationOutcome Outcome, string? ErrorKey = null,
    NativeAuthState? AuthState = null);

public enum NativePasswordRecoveryOutcome
{
    Accepted, Rejected, TransportFailure, Unavailable
}

public sealed record NativePasswordRecoveryResult(
    NativePasswordRecoveryOutcome Outcome, string? ErrorKey = null);

/// <summary>
/// The result of Delete My Account. <see cref="AuthState"/> is the presenter state after the
/// request: Sign In when the account is deleted, unchanged when the server refused it.
/// <see cref="FailureDetailKey"/> is the resource key for the server's reason for a refused
/// delete, when it is one of the known reasons.
/// </summary>
public sealed record NativeAccountDeletionResult(
    bool Deleted, NativeAuthState AuthState, string? FailureDetailKey = null);

public sealed record NativeOnboardingDraft(
    string Name, string NativeLanguage, string TargetLanguage,
    int PreferredSessionMinutes = 15, string TargetCefrLevel = "A2");

public enum NativeOnboardingOutcome { Success, Invalid, Blocked, Failed }

public sealed record NativeOnboardingResult(
    NativeOnboardingOutcome Outcome, string? ErrorKey = null,
    int ContentStepsDone = 0);

/// <summary>
/// Native onboarding and profile pickers, read from the one shared definition
/// (<see cref="LearnerProfileOptions"/>) that the web pages and the profile API use.
/// </summary>
public static class NativeOnboardingOptions
{
    public static ImmutableArray<string> NativeLanguages { get; } =
        [.. LearnerProfileOptions.Languages];
    public static ImmutableArray<string> TargetLanguages { get; } =
        [.. LearnerProfileOptions.TargetLanguages];
    public static ImmutableArray<string> DisplayLanguages { get; } =
        [.. LearnerProfileOptions.DisplayLanguages];
    public static ImmutableArray<int> SessionMinutes { get; } =
        [.. LearnerProfileOptions.SessionMinutes];
    public static ImmutableArray<string> CefrLevels { get; } =
        [.. LearnerProfileOptions.CefrLevels];

    /// <summary>
    /// Whether onboarding may move on from <paramref name="step"/>: never while busy; the
    /// language steps need a choice and the name step a name (source Onboarding.razor
    /// CanProceed). The Next button's state and the step guard both read this.
    /// </summary>
    public static bool CanGoNext(int step, NativeOnboardingDraft draft, bool busy) =>
        !busy && step switch
        {
            1 => !string.IsNullOrWhiteSpace(draft.NativeLanguage),
            2 => !string.IsNullOrWhiteSpace(draft.TargetLanguage),
            3 => !string.IsNullOrWhiteSpace(draft.Name),
            _ => true,
        };
}

public sealed record NativePlanCard(
    string Id,
    PlanActivityType Activity,
    string Title,
    string Description,
    int EstimatedMinutes,
    int MinutesSpent,
    bool IsCompleted,
    string? ResourceId,
    string? SkillId,
    ImmutableArray<string> FocusVocabularyIds,
    string AccessibilityId = NativeAccess.PlanCard,
    string? TitleKey = null,
    string? DescriptionKey = null,
    string? ResourceTitle = null,
    int? VocabDueCount = null,
    bool IsExtra = false);

public enum NativeDashboardMode { TodaysPlan, ChooseOwn }

/// <summary>A Library row's Study this: chosen, none of its resources offered, or Self study could not load.</summary>
public enum NativeStudyThisOutcome { Chosen, NotOffered, Unavailable }

public sealed record NativeNumberContextStat(
    string ContextCode, int CorrectCount, int TotalCount,
    int DueCount, int MasteryPercentage);

/// <summary>A resource or skill offered to choose; a skill carries its description for the Guided card's skill sheet.</summary>
public sealed record NativeChooseOwnOption(string Id, string Title, string? Description = null);

/// <summary>Words newly Known today and words that moved up a stage today (Known ones included).</summary>
public sealed record NativeStudyToday(int Known, int MovedUp)
{
    public bool HasStudied => MovedUp > 0;
}

/// <summary>A Self study combination studied before: its resources, its skill, and when it was last used.</summary>
public sealed record NativeSelfStudyRecent(
    string Id, ImmutableArray<string> ResourceIds, string? SkillId, DateTime LastStudiedAt);

public sealed record NativeChooseOwnActivity(string Route, string LabelKey);

public sealed record NativeChooseOwnState(
    ImmutableArray<NativeChooseOwnOption> Resources,
    ImmutableArray<NativeChooseOwnOption> Skills,
    ImmutableArray<string> SelectedResourceIds,
    string? SelectedSkillId,
    bool ShowAllActivities = false,
    string? ErrorKey = null);

/// <summary>What opening a quiz plan card came to: the opened page's state, or, when the card was refused, the reloaded plan.</summary>
public sealed record NativePlanCardOpen<T>(T? Opened, NativeDashboardState? Recovered) where T : class;

/// <summary>An activity plan card's launch and the owner it was made for, or the reloaded plan when it was refused.</summary>
public sealed record NativeActivityCardLaunch(
    string LaunchOwner, NativeActivityLaunch? Launch, NativeDashboardState? Recovered);

public sealed record NativeDashboardState(
    NativePhase Phase,
    DateOnly? PlanDate = null,
    ImmutableArray<NativePlanCard> Cards = default,
    string? ErrorKey = null,
    bool HasPendingSync = false,
    int CompletedCount = 0,
    int TotalCount = 0,
    int EstimatedTotalMinutes = 0,
    int MinutesSpent = 0,
    double CompletionPercentage = 0,
    int CurrentStreak = 0,
    int LongestStreak = 0,
    PlanNarrativeDto? Narrative = null,
    string? Rationale = null,
    VocabProgressSummary? VocabSummary = null)
{
    public NativeDashboardMode Mode { get; init; } = NativeDashboardMode.TodaysPlan;
    public bool IsNewUser { get; init; }
    public ImmutableArray<NativeNumberContextStat> NumberContexts { get; init; }
    public string? NumberErrorKey { get; init; }
    /// <summary>Number mastery exists only for Korean learners; other target languages omit the section.</summary>
    public bool NumbersApplicable { get; init; }
    /// <summary>Vocabulary statistics load independently of the plan, as in the source dashboard.</summary>
    public string? VocabErrorKey { get; init; }
    /// <summary>
    /// True while the vocabulary and number statistics of this load are still being read
    /// (source <c>isLoading</c>). They are published before the plan finishes loading.
    /// </summary>
    public bool StatisticsLoading { get; init; }
    /// <summary>The owner's current profile name, read on every load (source WelcomeMessage).</summary>
    public string? ProfileName { get; init; }
    /// <summary>The language the owner studies, read on every load (the Study header names it).</summary>
    public string? TargetLanguage { get; init; }
    /// <summary>
    /// The languages the Study header can switch to: the profile's and those of the owner's
    /// resources that the app supports, the current one included. One or none: no switcher.
    /// </summary>
    public ImmutableArray<string> StudyLanguages { get; init; } = [];
    /// <summary>
    /// The languages the Study header's switch offers under "Add a language": those the app
    /// teaches that the learner does not study yet, without their native language.
    /// </summary>
    public ImmutableArray<string> AddableLanguages { get; init; } = [];
    /// <summary>
    /// With <see cref="IsNewUser"/>: the language being studied has nothing to study yet and
    /// the learner has content in another, so the start view names it
    /// (<see cref="NativeStudyStart"/>). Null: the learner has nothing in any language (the welcome).
    /// </summary>
    public string? StartLanguage { get; init; }
    /// <summary>Whether the Study header's switch offers <paramref name="language"/>, to switch to or to add.</summary>
    public bool OffersLanguage(string language) =>
        StudyLanguages.Contains(language) || AddableLanguages.Contains(language);
    /// <summary>What today's study changed: null before a load reads it, or when it could not be read.</summary>
    public NativeStudyToday? StudyToday { get; init; }
    /// <summary>The Self study combinations studied in the current language, last used first.</summary>
    public ImmutableArray<NativeSelfStudyRecent> RecentSelfStudy { get; init; } = [];
    /// <summary>Daily Review today: its counts for the tile and the Guided card, never its words. Null when it could not be read.</summary>
    public SentenceStudio.Services.DailyReview.DailyReviewDay? DailyReview { get; init; }
    /// <summary>The study time the plan was made for, in minutes; 0 when unknown.</summary>
    public int SessionMinutes { get; init; }
    /// <summary>
    /// What a Regenerate Plan did, to be shown once as a toast: the plan is the same as before,
    /// or it changed. Null for every other load.
    /// </summary>
    public NativeMessage? PlanNotice { get; init; }
    public NativeChooseOwnState? ChooseOwn { get; init; }
    /// <summary>
    /// Word and Known counts of the resources the Study screen names (the plan's and the Self
    /// study choice), by resource id. A resource missing here shows no counts.
    /// </summary>
    public ImmutableDictionary<string, SentenceStudio.Application.Vocabulary.ResourceWordStats> ResourceStats { get; init; } =
        ImmutableDictionary<string, SentenceStudio.Application.Vocabulary.ResourceWordStats>.Empty;
    /// <summary>Set when the word counts could not be read; the screen says so instead of showing none silently.</summary>
    public string? ResourceStatsErrorKey { get; init; }
    /// <summary>
    /// The plan card that could not be opened, set on a reloaded, ready plan so the screen says
    /// so above the cards instead of replacing them with an error.
    /// </summary>
    public NativePlanCard? RefusedCard { get; init; }

    public ImmutableArray<TagInsightDto> StrugglingCategories =>
        Narrative?.VocabInsight?.StrugglingCategories
            .Where(category => category.TotalAttempts > 0
                && category.AverageAccuracy < 0.6f).ToImmutableArray() ?? [];

    public ImmutableArray<TagInsightDto> NewCategories =>
        Narrative?.VocabInsight?.StrugglingCategories
            .Where(category => category.TotalAttempts == 0).ToImmutableArray() ?? [];

    public ImmutableArray<TagInsightDto> DoingWellCategories =>
        Narrative?.VocabInsight?.StrugglingCategories
            .Where(category => category.TotalAttempts > 0
                && category.AverageAccuracy >= 0.6f).ToImmutableArray() ?? [];
}

/// <summary>Owner/date/item and source launch context travel together; never accept a bare item ID.</summary>
public sealed record NativeQuizLaunch(
    string UserId,
    DateOnly PlanDate,
    string PlanItemId,
    ImmutableArray<string> ResourceIds,
    string? SkillId,
    ImmutableArray<string> FocusVocabularyIds,
    bool DueOnly = false)
{
    public bool IsRepractice { get; init; }
}

public sealed record NativeQuizSettingsState(
    string Direction, bool AutoPlayAudio, bool ShowMnemonics,
    bool UseTextPrompt, bool UseAudioPrompt, bool UsePhotoPrompt,
    int AutoAdvanceDurationMs, string VoiceLanguage, string VoiceId)
{
    public ImmutableArray<NativeQuizVoiceOption> VoiceOptions { get; init; } = [];
    public string? ErrorKey { get; init; }
    /// <summary>Multiple-choice options start hidden until the learner shows them (issue 757).</summary>
    public bool HideChoicesUntilRevealed { get; init; }
    /// <summary>Milliseconds before hidden options show themselves; 0 is tap only (issue 789).</summary>
    public int HideChoicesRevealDelayMs { get; init; }
    /// <summary>The word editor shows a reference sentence's translation only after a tap (issue 782).</summary>
    public bool HideReferenceTranslationsUntilTapped { get; init; }
}

public sealed record NativeQuizVoiceOption(string Id, string Name);

public sealed record NativeQuizChoice(string Text, string AccessibilityId = NativeAccess.QuizChoice)
{
    public string? AudioLanguage { get; init; }
    /// <summary>The choice in the other language, its word or its meaning. Null until the question is answered.</summary>
    public string? Other { get; init; }
}

public sealed record NativeQuizResult(
    string WordId,
    string TargetLanguageTerm,
    string NativeLanguageTerm,
    bool WasCorrect,
    bool ReadyToRotateOut = false,
    // The learner marked the word Known: the summary says Known, not Incorrect (issue 245).
    bool MarkedKnown = false);

public sealed record NativeQuizPrompt(
    string WordId,
    string? PromptText,
    string? PromptLanguage,
    string? PromptAudioText,
    string? PhotoUri,
    bool IsTargetLanguagePrompt,
    bool ShowWrittenPrompt,
    bool CanPlayPromptAudio,
    bool ShowPhoto,
    bool TargetLanguageEngaged,
    string PhotoAccessibilityKey = NativeText.QuizPhoto)
{
    public NativeQuizPhotoAsset? Photo { get; init; }
    public bool PhotoRequested { get; init; }
    /// <summary>Source shows the photo prompt control whenever the turn has a
    /// prompt image and the photo modality is on, including after the learner
    /// hid the image, so it can be shown again.</summary>
    public bool CanTogglePhoto { get; init; }
    public bool CanTogglePhotoText { get; init; }
    public bool ShowTextWithPhoto { get; init; }
}

public sealed record NativeQuizPhotoAsset(byte[] Bytes, string ContentType);

public sealed record NativeQuizSentenceHint(string ExampleSentenceId, string TargetSentence);

/// <summary>
/// "Use in a sentence": the learner produces a target-language sentence from the target word
/// alone. It carries no native-language translation, so no head can show or announce it
/// (the web/MAUI source header dropped it too, B70).
/// </summary>
public sealed record NativeQuizSentencePrompt(
    string WordId,
    string TargetLanguageTerm,
    string TargetLanguage,
    string InstructionKey = "VocabQuiz_WriteOneSentence",
    string AccessibilityId = NativeAccess.QuizAnswer);

/// <summary>Where a saved quiz goes on: a question of the round, or the end of a finished <paramref name="Round"/>.</summary>
public sealed record NativeQuizPickUp(int Question, int Questions, int Round);

public sealed record NativeQuizState(
    NativePhase Phase,
    NativeDestination Destination,
    NativeQuizPrompt? Prompt = null,
    ImmutableArray<NativeQuizChoice> Choices = default,
    string? Mode = null,
    string? FeedbackKey = null,
    string? CorrectAnswerAfterGrading = null,
    string? ErrorKey = null,
    bool RequiresCorrection = false,
    bool CanSubmit = false,
    int CurrentTurn = 0,
    int TurnsInRound = 0,
    int TotalTurns = 0,
    int CorrectCount = 0,
    int RoundsCompleted = 0,
    TimeSpan Elapsed = default,
    bool HasPendingSync = false,
    NativeQuizOverlay Overlay = NativeQuizOverlay.None,
    NativeQuizSentencePrompt? Sentence = null,
    string? TurnId = null,
    string? SelectedAnswer = null,
    bool? AnswerWasCorrect = null,
    int WordsMastered = 0,
    ImmutableArray<NativeQuizResult> Results = default,
    string? CompleteForm = null,
    string? FeedbackMnemonicText = null,
    string? FeedbackPhotoCandidateUri = null,
    VocabQuizWordFacts? Details = null)
{
    /// <summary>One for each question the round began with.</summary>
    public ImmutableArray<VocabQuizMark> Marks { get; init; } = [];
    /// <summary>A wrong choice stays on screen until Next.</summary>
    public bool WaitsForNext { get; init; }
    /// <summary>What was asked, in writing, once it is answered: a question that was only heard or seen shows it then.</summary>
    public string? Asked { get; init; }
    /// <summary>The word in a stored sentence, once it is answered right.</summary>
    public string? Example { get; init; }
    /// <summary>What the finished round came to, word by word.</summary>
    public ImmutableArray<VocabQuizRoundWord> Words { get; init; } = [];
    /// <summary>The words missed today can be in tomorrow's Daily Review.</summary>
    public bool MissesComeBack { get; init; }
    public NativeQuizPickUp? PickUp { get; init; }
    /// <summary>The learner said that the answer was right after all.</summary>
    public bool Overridden { get; init; }
    /// <summary>The language of the words, and the one their meanings are in.</summary>
    public string TargetLanguage { get; init; } = string.Empty;
    public string NativeLanguage { get; init; } = string.Empty;
    public ImmutableArray<NativeQuizSentenceHint> SentenceHints { get; init; } = [];
    /// <summary>
    /// Changes whenever the learner reaches a different question (or the summary) and stays the
    /// same while the same question moves from asking to feedback. The head uses it to scroll the
    /// page back to the top for a new question (issue 811). <see cref="CurrentTurn"/> cannot: a
    /// word that rotates out leaves it unchanged, and so does continuing a one-word round.
    /// </summary>
    public int QuestionScrollRequest => TurnId is null ? 0 : StringComparer.Ordinal.GetHashCode(TurnId);
    /// <summary>
    /// The "Use in a sentence" grade button reads Retry (it grades again) when no sentence
    /// could be graded, except while the card shows the failed save's own Retry: two buttons
    /// must not share the name and do different things (issue 619).
    /// </summary>
    public bool SentenceGradeButtonIsRetry =>
        !SentenceResults.IsDefaultOrEmpty && SentenceResults.All(result => result.GradeUnavailable)
        && !(Phase == NativePhase.Error && ErrorKey == NativeText.SaveFailed);
    /// <summary>
    /// The quiz opened with nothing to ask because every word in the chosen scope is Known
    /// (issue 235). The summary says so (<see cref="NativeText.QuizAllKnown"/>, the source's
    /// toast) in place of four zero statistics.
    /// </summary>
    public bool AllWordsKnown { get; init; }
    /// <summary>
    /// The round on this summary left no word to ask: each was mastered in the session or marked
    /// Known (issue 432). The summary says so (<see cref="NativeText.QuizNoWordsLeft"/>: nothing
    /// is saved as complete until Done) and offers fresh words
    /// (<see cref="NativeQuizPresenter.StartFreshWordsAsync"/>) or Done; Continue would only
    /// finish the quiz.
    /// </summary>
    public bool NoWordsLeft { get; init; }
    /// <summary>
    /// Mark Known (docs/known-words-plan.md) is offered for this question: Learner-led, a
    /// question or its feedback on screen, nothing open over it. The toolbar item shows only then.
    /// </summary>
    public bool CanMarkKnown { get; init; }
    /// <summary>
    /// The sample sentence button is offered: a target-language prompt. Its word may have no
    /// stored sentence yet; then <see cref="NativeQuizPresenter.ToggleSentenceHints"/> asks for one.
    /// </summary>
    public bool CanShowSentenceHints { get; init; }
    public bool SentenceHintsExpanded { get; init; }
    /// <summary>
    /// A sample sentence was asked for this question's word, which has none. The head calls
    /// <see cref="NativeQuizPresenter.WriteSentenceHintAsync"/> with this TurnId once, and shows
    /// the button as busy until the sentence or <see cref="SentenceHintFailed"/> arrives.
    /// </summary>
    public bool SentenceHintWriting { get; init; }
    /// <summary>The sample sentence for this question could not be written or saved; the button asks again.</summary>
    public bool SentenceHintFailed { get; init; }
    /// <summary>
    /// Issue 757: Hide answer choices is on and the learner has not shown this question's
    /// options yet. The head hides the options from sight and from assistive technology and
    /// offers Show answers (<see cref="NativeQuizPresenter.RevealChoices"/>); a pick is refused.
    /// </summary>
    public bool ChoicesHidden { get; init; }
    /// <summary>
    /// Issue 789: while <see cref="ChoicesHidden"/>, the head shows the options by itself after
    /// this many milliseconds by calling <c>RevealChoices</c> with this TurnId. 0 is tap only.
    /// </summary>
    public int ChoicesRevealDelayMs { get; init; }
    public bool CanPlayAnswerAudio { get; init; }
    /// <summary>
    /// This turn's prompt autoplays (AutoPlayVocabAudio) once the head has it on screen: the
    /// head calls <c>PlayAutoPromptAsync</c> for this TurnId after rendering the prompt.
    /// </summary>
    public bool AutoPlayPending { get; init; }
    public ImmutableArray<int> HeardAnswerChoiceIndices { get; init; } = [];
    public DateTimeOffset? FeedbackStartedAt { get; init; }
    public int AutoAdvanceDurationMs { get; init; }
    public ImmutableArray<VocabQuizSentenceGrade> SentenceResults { get; init; } = [];
    public int SentenceSuccessCount { get; init; }
    public bool IsSentenceSubmitting { get; init; }
    public string? SentenceDraft { get; init; }
}

public sealed record NativeQuizSentenceCommitReceipt(
    string SubmissionId, int SuccessCount,
    ImmutableArray<VocabQuizSentenceGrade> Results,
    VocabularyProgress? Progress);

/// <summary>The original vocabulary attempt is passed to shared scoring unchanged.</summary>
public sealed record NativeQuizCommitReceipt(string TurnId, VocabularyProgress Progress);
