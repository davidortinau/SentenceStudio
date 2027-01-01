using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Starting;

/// <summary>What is known about a signed-in account.</summary>
/// <param name="Words">The learner's words in every language.</param>
/// <param name="HasLevel">A level was chosen, in the profile or for a language: only a finished start or the learner does that.</param>
/// <param name="Finished">The start was finished, on any client (<see cref="LearnerSettings.StartFinished"/>).</param>
/// <param name="DraftSaved">A resource of the draft is there already: it was saved and only not removed.</param>
public sealed record StartAccount(
    string? Name, string? NativeLanguage, string? TargetLanguage, int Words, bool HasLevel, bool Finished, bool DraftSaved)
{
    /// <summary>
    /// Nobody has set this account up. Registering gives every profile English and Korean, so the languages
    /// alone say nothing.
    /// </summary>
    public bool IsUntouched => Words == 0 && !HasLevel && !Finished;
}

/// <summary>A new account's profile values, which the start does not ask.</summary>
public sealed record StartNewProfile(string Name, string DisplayLanguage, int SessionMinutes);

/// <summary>The profile's changes. Null <paramref name="New"/>: the account was set up before and keeps the rest.</summary>
/// <param name="Level">The level in the learned language, only where the learner has none for it.</param>
public sealed record StartProfile(string NativeLanguage, string TargetLanguage, string Level, StartNewProfile? New);

public sealed record StartResource(LearningResource Resource, IReadOnlyList<VocabularyWord> Words);

/// <summary>Everything one draft saves, in one transaction; saving it again changes nothing.</summary>
/// <param name="Profile">Null leaves the profile alone (an account that has words already).</param>
/// <param name="Skill">Made only when the learner has no skill in the language.</param>
/// <param name="Finished">The start is over on every client.</param>
public sealed record StartSave(
    string Owner, string? Email, string Language, StartProfile? Profile, SkillProfile Skill,
    IReadOnlyList<StartResource> Resources, bool Finished);

/// <summary>Reads what is known about the account and saves the draft for it: a device's database, or the server's.</summary>
public interface IStartStore
{
    /// <summary>Null for an absent owner.</summary>
    /// <param name="draftResourceIds">The IDs the draft's resources get for this owner.</param>
    Task<StartAccount?> LookAsync(
        string owner, IReadOnlyCollection<string> draftResourceIds, CancellationToken cancellationToken = default);

    /// <summary>Returns when it is committed; throws when it is not.</summary>
    Task SaveAsync(StartSave save, CancellationToken cancellationToken = default);
}

/// <summary>Whether the account's own content is here in full: a confirmed sync on a device, the server itself on the web.</summary>
public interface IStartConfirmation
{
    Task<bool> ConfirmAsync(string owner, CancellationToken cancellationToken = default);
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
        return (places.Length > 0 ? places : [StarterPlace]).Select(place => SyncIds.StartResource(owner, draft.Id, place)).ToArray();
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
