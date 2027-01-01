using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Starting;

/// <summary>What is known about a signed-in account.</summary>
/// <param name="CreatedAt">Null when it has no profile at all.</param>
/// <param name="Words">The learner's words in every language.</param>
/// <param name="Used">It holds something only a learner leaves behind (<see cref="StartTraces"/>).</param>
/// <param name="Finished">The start was finished, on any client (<see cref="LearnerSettings.StartFinished"/>).</param>
/// <param name="DraftSaved">A resource of the draft is there already: it was saved and only not removed.</param>
/// <param name="Traces">What it holds, so that what setting it up makes is told from what a learner leaves.</param>
public sealed record StartAccount(
    string? Name, string? NativeLanguage, string? TargetLanguage, DateTime? CreatedAt, int Words, bool Used, bool Finished, bool DraftSaved,
    StartTrace Traces = StartTrace.None)
{
    /// <summary>Somebody has used this account or set it up.</summary>
    public bool IsTouched => Words > 0 || Used || Finished;

    /// <summary>
    /// A new account nobody has set up, the only kind the start may fill. Registering gives every profile English and
    /// Korean, so the languages alone say nothing. In doubt it is not new: an older account never is.
    /// </summary>
    public bool IsUntouched => !IsTouched && (CreatedAt is not { } createdAt || StartDefaults.IsNew(createdAt));

    /// <summary>
    /// Holds nothing that a start under way does not make itself before its words: no more than the profile, a skill and a
    /// level, on an account made since the release. Whether one is under way, only its draft knows.
    /// </summary>
    public bool CanBeBeingSetUp => Words == 0 && !Finished && (Traces & ~(StartTrace.Level | StartTrace.Skill)) == 0
        && (CreatedAt is not { } createdAt || StartDefaults.IsNew(createdAt));

    /// <summary>Without both languages nothing can be studied, and every client sends the account to the start.</summary>
    public bool LacksLanguage => string.IsNullOrWhiteSpace(NativeLanguage) || string.IsNullOrWhiteSpace(TargetLanguage);
}

[Flags]
public enum StartTrace
{
    None = 0,

    /// <summary>A language's own level.</summary>
    Level = 1,
    Skill = 2,

    /// <summary>Anything else a learner leaves behind, a deleted word included.</summary>
    More = 4,
}

/// <summary>What shows that an account has been used, asked the same way of a device's database and of the server's.</summary>
public static class StartTraces
{
    private static readonly (string Table, string Owner)[] Tables =
    [
        ("VocabularyWord", "UserProfileId"), ("VocabularyProgress", "UserId"),
        ("VocabularyStageChange", "UserProfileId"), ("DailyPlan", "UserProfileId"), ("DailyPlanCompletion", "UserProfileId"),
        ("ActivitySession", "UserId"), ("ExampleSentence", "UserProfileId"), ("NumberMasteryProgress", "UserProfileId"),
        ("SelfStudyRecent", "UserProfileId"), ("StreamHistory", "UserProfileId"), ("UserActivity", "UserProfileId"),
        ("NumberAttempt", "UserProfileId"), ("WordAssociationScore", "UserProfileId"), ("MinimalPair", "UserId"),
        ("MinimalPairSession", "UserId"), ("DiaryEntry", "UserProfileId"), ("VocabularyLookup", "UserProfileId"),
        ("SceneImage", "UserProfileId"), ("Conversation", "UserProfileId"), ("ConversationScenario", "UserProfileId"),
        ("MonitoredChannel", "UserProfileId"), ("VideoImport", "UserProfileId"), ("VocabularyDuplicateDecision", "UserProfileId"),
        ("DailyReviewWord", "UserProfileId"), ("DailyReviewAnswer", "UserProfileId"),
    ];

    /// <summary>
    /// The <see cref="StartTrace"/> of the owner (<c>@owner</c>) as a number. Smart lists do not count, nor do quiz and voice
    /// settings: a device writes those by itself. <paramref name="no"/> is how the database writes false.
    /// </summary>
    public static string Sql(string no)
    {
        string Setting(params string[] names) => "EXISTS (SELECT 1 FROM \"LearnerSetting\" WHERE \"UserProfileId\" = @owner AND \"Name\" IN ("
            + string.Join(", ", names.Select(name => $"'{name}'")) + "))";
        string When(StartTrace trace, string holds) => $"CASE WHEN {holds} THEN {(int)trace} ELSE 0 END";
        return "SELECT " + string.Join(" + ",
            When(StartTrace.Level, Setting(LearnerSettings.CurrentLevel)),
            When(StartTrace.Skill, "EXISTS (SELECT 1 FROM \"SkillProfile\" WHERE \"UserProfileId\" = @owner)"),
            When(StartTrace.More, string.Join(" OR ", Tables.Select(table => $"EXISTS (SELECT 1 FROM \"{table.Table}\" WHERE \"{table.Owner}\" = @owner)")
                .Append($"EXISTS (SELECT 1 FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND \"IsSmartResource\" = {no})")
                .Append(Setting(LearnerSettings.GoalLevel, LearnerSettings.SessionMinutes, LearnerSettings.DisplayLanguage))))) + " AS \"Value\"";
    }

    /// <summary>Whether the profile is no longer as registering made it. Its name and time zone are not chosen in the app alone.</summary>
    public static bool Edited(UserProfile profile)
    {
        var made = new UserProfile();
        return profile.NativeLanguage != made.NativeLanguage || profile.TargetLanguage != made.TargetLanguage
            || !string.IsNullOrWhiteSpace(profile.TargetLanguages) || !string.IsNullOrWhiteSpace(profile.DisplayLanguage)
            || !string.IsNullOrWhiteSpace(profile.TargetCEFRLevel) || !string.IsNullOrWhiteSpace(profile.OpenAI_APIKey)
            || profile.PreferredSessionMinutes != made.PreferredSessionMinutes || profile.LearningMode != made.LearningMode
            || profile.VocabQuizShowTextWithPhoto != made.VocabQuizShowTextWithPhoto;
    }
}

/// <summary>A new account's profile. An account somebody has set up keeps its own.</summary>
public sealed record StartProfile(
    string Name, string NativeLanguage, string TargetLanguage, string DisplayLanguage, int SessionMinutes, string Level);

/// <summary>What is saved where an account has no language of its own; one that is there stays.</summary>
public sealed record StartLanguages(string NativeLanguage, string TargetLanguage);

public sealed record StartResource(LearningResource Resource, IReadOnlyList<VocabularyWord> Words);

/// <summary>Everything one draft saves, in one transaction; saving it again changes nothing.</summary>
/// <param name="Profile">Null leaves the profile alone (an account somebody has set up).</param>
/// <param name="Skill">Made only when the learner has no skill in the language; null with the profile.</param>
/// <param name="Finished">The start is over on every client.</param>
/// <param name="Languages">The languages for an account somebody has set up that lacks one; with no <paramref name="Profile"/>.</param>
public sealed record StartSave(
    string Owner, string? Email, string Language, StartProfile? Profile, SkillProfile? Skill,
    IReadOnlyList<StartResource> Resources, bool Finished, StartLanguages? Languages = null);

/// <summary>Reads what is known about the account and saves the draft for it: a device's database, or the server's.</summary>
public interface IStartStore
{
    /// <summary>Null for an absent owner.</summary>
    /// <param name="draftResourceIds">The IDs the draft's resources get for this owner.</param>
    Task<StartAccount?> LookAsync(
        string owner, IReadOnlyCollection<string> draftResourceIds, CancellationToken cancellationToken = default);

    /// <summary>Returns when it is committed; throws when it is not.</summary>
    Task SaveAsync(StartSave save, CancellationToken cancellationToken = default);

    /// <summary>The levels of a language's words the learner has added (<see cref="LevelWords.Added"/>).</summary>
    Task<IReadOnlySet<int>> AddedLevelsAsync(string owner, string language, CancellationToken cancellationToken = default);
}

/// <summary>Whether the account's own content is here in full: a confirmed sync on a device, the server itself on the web.</summary>
public interface IStartConfirmation
{
    Task<bool> ConfirmAsync(string owner, CancellationToken cancellationToken = default);

    /// <summary>The learner asks to try again: the next confirmation reaches the server and does not repeat a remembered failure.</summary>
    void TryAgain()
    {
    }
}

/// <summary>Starter words by the AI, for a language without a reviewed pack. Not saved; empty when it gave none.</summary>
public interface IStarterWordWriter
{
    Task<IReadOnlyList<VocabularyWord>> WriteAsync(
        string owner, string nativeLanguage, string targetLanguage, CancellationToken cancellationToken = default);
}

/// <summary>A draft as the rows it becomes for one owner.</summary>
public static class StartContent
{
    private const string StarterPlace = "starter";

    /// <summary>The draft's resources: one for each place a tapped word was met, or the starter's.</summary>
    public static IReadOnlyList<string> ResourceIds(string owner, StartDraft draft, StartWordList? list)
    {
        var places = Tapped(draft, list).Select(word => word.Source).Distinct().ToArray();
        return (places.Length > 0 ? places : Level(draft) > 0 ? ["level-1"] : [StarterPlace]).Select(place => SyncIds.StartResource(owner, draft.Id, place)).ToArray();
    }

    /// <summary>The words by level the draft asks for.</summary>
    public static int Level(StartDraft draft) => LevelWords.Valid(draft.Level, LevelWords.For(draft.Learning, draft.ExplainIn));

    /// <summary>How many words the draft has: a tapped one that is also in the level counts once.</summary>
    public static int Count(StartDraft draft, StartWordList? list)
    {
        var tapped = Tapped(draft, list);
        if (Level(draft) is not (> 0 and var level) || LevelWords.For(draft.Learning, draft.ExplainIn) is not { } levels)
            return tapped.Count;
        var terms = tapped.Count == 0 ? null : levels.Words.Where(word => word.Level <= level).Select(word => word.Term).ToHashSet(StringComparer.Ordinal);
        return levels.CountUpTo(level) + tapped.Count(word => !terms!.Contains(word.Term));
    }

    /// <summary>The tapped words that are on the list, each once.</summary>
    public static IReadOnlyList<StartWord> Tapped(StartDraft draft, StartWordList? list) =>
        list is null ? [] : draft.Tapped.Distinct(StringComparer.Ordinal).Select(list.Find).OfType<StartWord>().ToArray();

    /// <param name="text">The app's texts now: a title is stored in the language it was made in.</param>
    public static IReadOnlyList<StartResource> FromTapped(
        string owner, StartDraft draft, StartWordList list, Func<string, string> text, DateTime at)
    {
        var tapped = Tapped(draft, list);
        return StartWords.Places.Where(place => tapped.Any(word => word.Source == place)).Select(place =>
            Resource(owner, draft, place, text(StartWords.ResourceTextKey(place)), null, null, place, at,
                tapped.Where(word => word.Source == place).Select(word => new VocabularyWord
                {
                    TargetLanguageTerm = word.Term, NativeLanguageTerm = word.Meaning, Lemma = word.Lemma,
                    PartOfSpeech = word.PartOfSpeech,
                }))).ToArray();
    }

    /// <summary>The starter words as one resource, tagged as every client's starter is.</summary>
    public static StartResource Starter(
        string owner, StartDraft draft, IEnumerable<VocabularyWord> words, Func<string, string> text, DateTime at) =>
        Resource(owner, draft, StarterPlace, text("Start_StarterTitle"), text("Start_StarterDescription"), "starter,vocabulary",
            null, at, words.DistinctBy(word => VocabularyDuplicatePolicy.NormalizeTargetTerm(word.TargetLanguageTerm)));

    public static SkillProfile Skill(string owner, StartDraft draft, Func<string, string> text, DateTime at)
    {
        var language = LearnerProfileOptions.LanguageNameKey(draft.Learning) is { } key ? text(key) : draft.Learning;
        return new()
        {
            Id = SyncIds.StartSkill(owner, draft.Id), UserProfileId = owner, Language = draft.Learning,
            Title = string.Format(System.Globalization.CultureInfo.CurrentCulture, text("Start_SkillTitle"), language),
            CreatedAt = at, UpdatedAt = at,
        };
    }

    private static StartResource Resource(string owner, StartDraft draft, string place, string title, string? description,
        string? tags, string? source, DateTime at, IEnumerable<VocabularyWord> words)
    {
        var made = words.ToArray();
        foreach (var word in made)
        {
            word.Id = SyncIds.StartWord(owner, draft.Id, word.TargetLanguageTerm!.Trim());
            word.UserProfileId = owner;
            word.Language = draft.Learning;
            if (word.LexicalUnitType == LexicalUnitType.Unknown)
                word.LexicalUnitType = VocabularyClassificationRules.ClassifyHeuristic(word.TargetLanguageTerm!, word.Tags);
            (word.CreatedAt, word.UpdatedAt) = (at, at);
        }
        return new(new LearningResource
        {
            Id = SyncIds.StartResource(owner, draft.Id, place), UserProfileId = owner, Title = title, Description = description,
            MediaType = "Vocabulary List", Language = draft.Learning, Tags = tags, SourceKind = source, CreatedAt = at, UpdatedAt = at,
        }, made);
    }

    /// <summary>
    /// The learner's own word that a new one would repeat: the same term, as the duplicate check compares
    /// it, among their words in the language. Of several, the one with the same meaning, then the first by ID.
    /// </summary>
    public static string? SameWord(VocabularyWord made, IEnumerable<(string Id, string? Term, string? Meaning)> own)
    {
        var term = VocabularyDuplicatePolicy.NormalizeTargetTerm(made.TargetLanguageTerm);
        var meaning = VocabularyDuplicatePolicy.NormalizeMeaning(made.NativeLanguageTerm);
        return own.Where(word => VocabularyDuplicatePolicy.NormalizeTargetTerm(word.Term) == term)
            .OrderBy(word => VocabularyDuplicatePolicy.NormalizeMeaning(word.Meaning) != meaning)
            .ThenBy(word => word.Id, StringComparer.Ordinal).Select(word => word.Id).FirstOrDefault();
    }
}
