using System.Globalization;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services.Starting;

/// <summary>A word of a level, with every meaning its spelling has on the list.</summary>
public sealed record LevelWord(int Level, string Term, string Meaning, VocabularyPartOfSpeech PartOfSpeech);

/// <summary>A language's words by level, explained in another language.</summary>
public sealed record LevelWordList(string Language, string ExplainedIn, IReadOnlyList<LevelWord> Words)
{
    private readonly int[] _counts = Words.GroupBy(word => word.Level).OrderBy(group => group.Key).Select(group => group.Count()).ToArray();

    public int Levels => _counts.Length;

    /// <summary>The words up to this level: who studied level 2 has met level 1 too.</summary>
    public int CountUpTo(int level) => _counts.Take(level).Sum();
}

/// <summary>
/// "Korean words by level" (docs/moeum.md): the words of somebody who studied before, all at once, at the start and from the
/// Library's Quick add. They come as met. The sources and their licences are named in the file and on the page
/// (<see cref="SourceTextKey"/>). A language without a list offers none.
/// </summary>
public static class LevelWords
{
    public const string TitleTextKey = "Levels_Title";
    public const string SourceTextKey = "Levels_Source";

    private static readonly Lazy<LevelWordList> Korean = new(() => Read("Korean", "English", "korean"));

    public static LevelWordList? For(string? language, string? explainedIn) => language == "Korean" && explainedIn == "English" ? Korean.Value : null;

    /// <summary>The level a choice stands for, kept inside what the list has; 0 is none.</summary>
    public static int Valid(int level, LevelWordList? list) => list is null ? 0 : Math.Clamp(level, 0, list.Levels);

    /// <summary>"Level 1", "Levels 1 and 2".</summary>
    public static string Name(int level, Func<string, string> text) =>
        level == 1 ? text("Levels_One") : string.Format(CultureInfo.CurrentCulture, text("Levels_UpTo"), level - 1, level);

    /// <summary>How a level's resource is recognised, whatever it is called now.</summary>
    public static string Tag(string language, int level) => $"words-by-level,{language.ToLowerInvariant()}-level-{level}";

    /// <summary>The levels somebody has added, from the tags of their resources.</summary>
    public static IReadOnlySet<int> Added(string language, IEnumerable<string?> tags)
    {
        var start = language.ToLowerInvariant() + "-level-";
        return tags.SelectMany(tag => (tag ?? string.Empty).Split(',', StringSplitOptions.TrimEntries))
            .Where(tag => tag.StartsWith(start, StringComparison.Ordinal))
            .Select(tag => int.TryParse(tag.AsSpan(start.Length), NumberStyles.None, CultureInfo.InvariantCulture, out var level) ? level : 0)
            .Where(level => level > 0).ToHashSet();
    }

    /// <summary>One resource for each level up to <paramref name="level"/> that is not there yet.</summary>
    /// <param name="seed">Names this adding: saving it again makes the same rows, and adding a deleted level later makes new ones.</param>
    public static IReadOnlyList<StartResource> Resources(
        string owner, string seed, LevelWordList list, int level, IReadOnlySet<int> added, Func<string, string> text, DateTime at) =>
        Enumerable.Range(1, Valid(level, list)).Where(each => !added.Contains(each)).Select(each => new StartResource(new LearningResource
        {
            Id = SyncIds.StartResource(owner, seed, "level-" + each), UserProfileId = owner,
            Title = string.Format(CultureInfo.CurrentCulture, text("Levels_ResourceTitle"), each), Description = text(SourceTextKey),
            MediaType = "Vocabulary List", Language = list.Language, Tags = Tag(list.Language, each), SourceKind = WordSources.List,
            CreatedAt = at, UpdatedAt = at,
        }, list.Words.Where(word => word.Level == each).Select(word => new VocabularyWord
        {
            Id = SyncIds.LevelWord(owner, seed, word.Term), UserProfileId = owner, Language = list.Language,
            TargetLanguageTerm = word.Term, NativeLanguageTerm = word.Meaning, Lemma = word.Term, PartOfSpeech = word.PartOfSpeech,
            LexicalUnitType = LexicalUnitType.Word, CreatedAt = at, UpdatedAt = at,
        }).ToArray())).ToArray();

    private static LevelWordList Read(string language, string explainedIn, string file)
    {
        using var stream = typeof(LevelWords).Assembly.GetManifestResourceStream($"SentenceStudio.Levels.{file}.tsv")
            ?? throw new InvalidOperationException($"The words by level of {language} are not in the app.");
        using var reader = new StreamReader(stream);
        var words = new List<LevelWord>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Length == 0 || line[0] == '#')
                continue;
            var part = line.Split('\t');
            words.Add(new(int.Parse(part[0], CultureInfo.InvariantCulture), part[1], part[2], part[3] switch
            {
                "noun" => VocabularyPartOfSpeech.Noun,
                "verb" => VocabularyPartOfSpeech.Verb,
                "adjective" => VocabularyPartOfSpeech.Adjective,
                "adverb" => VocabularyPartOfSpeech.Adverb,
                "counter" => VocabularyPartOfSpeech.Counter,
                "expression" => VocabularyPartOfSpeech.Expression,
                _ => VocabularyPartOfSpeech.Other,
            }));
        }
        return new(language, explainedIn, words);
    }
}

/// <summary>The Library's Quick add of words by level, the same on every client: what is offered, and the adding.</summary>
public sealed class LevelAdding(IStartStore store, LevelWordList list, string owner, IReadOnlySet<int> added)
{
    // One for the page: tapping the button again after a failure saves the same rows.
    private readonly string _seed = Guid.NewGuid().ToString();

    public static async Task<LevelAdding?> OpenAsync(IStartStore store, string owner, string? language, string? explainedIn, CancellationToken cancellationToken = default) =>
        string.IsNullOrWhiteSpace(owner) || LevelWords.For(language, explainedIn) is not { } list ? null
            : new(store, list, owner, await store.AddedLevelsAsync(owner, list.Language, cancellationToken));

    public int Levels => list.Levels;

    /// <summary>The level picked; the lowest that adds something at first, 0 when all are there.</summary>
    public int Level { get; private set; } = Enumerable.Range(1, list.Levels).FirstOrDefault(level => !added.Contains(level));

    public void Pick(int level) => Level = IsAdded(level) ? Level : LevelWords.Valid(level, list);

    /// <summary>Every level up to this one is there.</summary>
    public bool IsAdded(int level) => Enumerable.Range(1, level).All(added.Contains);

    /// <summary>How many words this choice adds: those of a level that is there are not counted again.</summary>
    public int Count(int level) => Enumerable.Range(1, level).Where(each => !added.Contains(each)).Sum(each => list.CountUpTo(each) - list.CountUpTo(each - 1));

    /// <summary>The resources the last adding made.</summary>
    public IReadOnlyList<string> SavedIds { get; private set; } = [];

    /// <summary>Saves the picked words; throws when nothing was saved.</summary>
    public async Task<int> AddAsync(Func<string, string> text, CancellationToken cancellationToken = default)
    {
        var resources = LevelWords.Resources(owner, _seed, list, Level, added, text, DateTime.UtcNow);
        await store.SaveAsync(new StartSave(owner, null, list.Language, null, null, resources, Finished: false), cancellationToken);
        SavedIds = [.. resources.Select(each => each.Resource.Id)];
        return Count(Level);
    }
}

/// <summary>The learner's own words by their spelling, so that thousands of new ones find theirs without reading all of them each time.</summary>
public sealed class OwnWords
{
    private readonly HashSet<string> _ids = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<(string Id, string? Term, string? Meaning)>> _byTerm = new(StringComparer.Ordinal);

    public OwnWords(IEnumerable<(string Id, string? Term, string? Meaning)> own)
    {
        foreach (var word in own)
        {
            _ids.Add(word.Id);
            var term = VocabularyDuplicatePolicy.NormalizeTargetTerm(word.Term);
            if (_byTerm.TryGetValue(term, out var same))
                same.Add(word);
            else
                _byTerm[term] = [word];
        }
    }

    /// <summary>The word itself when it is there already, or the one it would repeat (<see cref="StartContent.SameWord"/>).</summary>
    public string? Find(VocabularyWord made) => _ids.Contains(made.Id) ? made.Id
        : _byTerm.TryGetValue(VocabularyDuplicatePolicy.NormalizeTargetTerm(made.TargetLanguageTerm), out var same) ? StartContent.SameWord(made, same) : null;
}
