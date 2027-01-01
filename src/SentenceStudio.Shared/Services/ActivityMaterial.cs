using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Reading;

namespace SentenceStudio.Services;

/// <summary>What an activity cannot do without.</summary>
public enum ActivityMaterial { None, Text, Video, Words }

/// <summary>What the adding needs of the app it runs in. Everything is the owner's, and a changed owner gets nothing.</summary>
public interface IActivityMaterialSource
{
    Task<string?> TargetLanguageAsync(string owner, CancellationToken cancellationToken);

    /// <summary>Whether the owner has words in their target language.</summary>
    Task<bool> HasWordsAsync(string owner, CancellationToken cancellationToken);

    Task<string?> VideoTitleAsync(string owner, string link, CancellationToken cancellationToken);

    Task<IReadOnlyList<TranscriptTrack>> CaptionsAsync(string owner, string link, CancellationToken cancellationToken);

    Task<string> ReadCaptionsAsync(string owner, TranscriptTrack track, CancellationToken cancellationToken);

    /// <summary>Saves the resource with its new words as one write. Its ID, or null when nothing was saved.</summary>
    Task<string?> SaveAsync(string owner, LearningResource resource, IReadOnlyList<VocabularyWord> words, CancellationToken cancellationToken);
}

/// <summary>
/// An activity that has nothing to work with lets the learner bring it in on the spot, and then starts with it:
/// a text to read, a video to watch, or words. The same on every client.
/// </summary>
public sealed class MaterialAdding
{
    private readonly IActivityMaterialSource _source;
    private readonly string _owner;
    private readonly string _language;
    private readonly string? _explainedIn;
    private readonly IStarterWordWriter? _starter;
    private readonly Func<string, string> _text;
    private readonly ILogger _logger;

    private MaterialAdding(IActivityMaterialSource source, string owner, string language, string? explainedIn, ActivityMaterial material, LevelAdding? levels,
        IStarterWordWriter? starter, Func<string, string> text, ILogger logger) =>
        (_source, _owner, _language, _explainedIn, Material, Levels, _starter, _text, _logger) = (source, owner, language, explainedIn, material, levels, starter, text, logger);

    /// <summary>What an activity needs; open practice brings its own.</summary>
    public static ActivityMaterial Needs(string? route) => route switch
    {
        StudyBoardRules.ReadingRoute => ActivityMaterial.Text,
        StudyBoardRules.VideoWatchingRoute => ActivityMaterial.Video,
        StudyBoardRules.DailyReviewRoute or StudyBoardRules.ConjugationRoute => ActivityMaterial.Words,
        _ => StudyBoardRules.Tile(route) is { UsesFocusContent: true } and not { Route: "diary" } ? ActivityMaterial.Words : ActivityMaterial.None,
    };

    /// <summary>Null when the activity needs nothing, or needs words and the owner has some: then it is empty for another reason.</summary>
    /// <param name="explainedIn">The learner's own language, for words by level.</param>
    public static async Task<MaterialAdding?> OpenAsync(IActivityMaterialSource source, IStartStore levels, IStarterWordWriter? starter, string owner, string route, string? explainedIn,
        Func<string, string> text, ILogger logger, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        var material = Needs(route);
        if (material == ActivityMaterial.None || material == ActivityMaterial.Words && await source.HasWordsAsync(owner, cancellationToken)
            || await source.TargetLanguageAsync(owner, cancellationToken) is not { Length: > 0 } language)
            return null;
        var offered = material == ActivityMaterial.Words ? await LevelAdding.OpenAsync(levels, owner, language, explainedIn, cancellationToken) : null;
        return new(source, owner, language, explainedIn, material, offered is { Level: > 0 } ? offered : null, starter, text, logger);
    }

    public ActivityMaterial Material { get; }

    /// <summary>Words by level, where the language has them.</summary>
    public LevelAdding? Levels { get; }

    /// <summary>Everyday words can be written for the learner: where there are none by level, explained in their own language.</summary>
    public bool OffersStarter => Material == ActivityMaterial.Words && Levels is null && _starter is not null && !string.IsNullOrWhiteSpace(_explainedIn);

    /// <summary>The text pasted, or the words with one on each line.</summary>
    public string Written { get; set; } = string.Empty;

    public string Link { get; set; } = string.Empty;

    public bool IsAdding { get; private set; }

    /// <summary>Why the last try added nothing.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>The pasted text. The resource it became, or null with <see cref="ErrorKey"/>.</summary>
    public Task<IReadOnlyList<string>?> AddTextAsync(CancellationToken cancellationToken = default) => AddAsync(() =>
    {
        var written = Written.Trim();
        var made = new LearningResource { Title = TitleOf(written), MediaType = "Article", Language = _language, Transcript = written };
        return ActivityResources.Works(StudyBoardRules.ReadingRoute, made) ? SaveAsync(made, [], cancellationToken) : throw new Refused("Material_NoText");
    }, cancellationToken);

    /// <summary>The video behind the link, with its captions in the language studied. For reading it has to have them.</summary>
    public Task<IReadOnlyList<string>?> AddVideoAsync(CancellationToken cancellationToken = default) => AddAsync(async () =>
    {
        if (VideoWatchingService.TryExtractVideoId(Link.Trim()) is not { Length: > 0 } id)
            throw new Refused("Material_NoLink");
        var link = "https://www.youtube.com/watch?v=" + id;
        string? title;
        try
        {
            title = await _source.VideoTitleAsync(_owner, link, cancellationToken);
        }
        catch (Exception error) when (error is not UnauthorizedAccessException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(error, "The video of a pasted link could not be read.");
            throw new Refused("Material_NoVideo");
        }
        var captions = string.Empty;
        try
        {
            var code = ReadingText.LanguageCode(_language);
            var tracks = (await _source.CaptionsAsync(_owner, link, cancellationToken))
                .Where(track => track.LanguageCode.StartsWith(code, StringComparison.OrdinalIgnoreCase)).OrderBy(track => track.IsAutoGenerated);
            if (tracks.FirstOrDefault() is { } track)
                captions = await _source.ReadCaptionsAsync(_owner, track, cancellationToken) ?? string.Empty;
        }
        catch (Exception error) when (error is not UnauthorizedAccessException && !cancellationToken.IsCancellationRequested && Material == ActivityMaterial.Video)
        {
            // It can be watched without them.
            _logger.LogWarning(error, "The captions of a pasted video could not be read.");
        }
        var made = new LearningResource
        {
            Title = string.IsNullOrWhiteSpace(title) ? _text("Material_VideoName") : title.Trim(), MediaType = "Video", Language = _language,
            MediaUrl = link, Transcript = captions.Trim(),
        };
        if (Material == ActivityMaterial.Text && !ActivityResources.Works(StudyBoardRules.ReadingRoute, made))
            throw new Refused("Material_NoCaptions");
        return await SaveAsync(made, [], cancellationToken);
    }, cancellationToken);

    /// <summary>The words written, one on each line with its meaning.</summary>
    public Task<IReadOnlyList<string>?> AddWordsAsync(CancellationToken cancellationToken = default) => AddAsync(() =>
    {
        var words = ReadWords(Written).Select(pair => new VocabularyWord
        {
            Id = Guid.NewGuid().ToString(), Language = _language, TargetLanguageTerm = pair.Word, NativeLanguageTerm = pair.Meaning,
            LexicalUnitType = VocabularyClassificationRules.ClassifyHeuristic(pair.Word, null),
        }).ToArray();
        return words.Length == 0 ? throw new Refused("Material_NoWords")
            : SaveAsync(new() { Title = _text("Material_WordsList"), MediaType = "Vocabulary List", Language = _language }, words, cancellationToken);
    }, cancellationToken);

    /// <summary>Everyday words, written for the learner as at the start.</summary>
    public Task<IReadOnlyList<string>?> AddStarterAsync(CancellationToken cancellationToken = default) => AddAsync(async () =>
    {
        IReadOnlyList<VocabularyWord> words = [];
        try
        {
            if (OffersStarter)
                words = await _starter!.WriteAsync(_owner, _explainedIn!, _language, cancellationToken);
        }
        catch (Exception error) when (error is not UnauthorizedAccessException && !cancellationToken.IsCancellationRequested)
        {
            _logger.LogWarning(error, "Everyday words could not be written.");
        }
        return words.Count == 0 ? throw new Refused("Material_NoStarter")
            : await SaveAsync(new() { Title = _text("Start_StarterTitle"), Description = _text("Start_StarterDescription"), MediaType = "Vocabulary List", Language = _language, Tags = "starter,vocabulary" }, words, cancellationToken);
    }, cancellationToken);

    /// <summary>The words up to the level picked.</summary>
    public Task<IReadOnlyList<string>?> AddLevelsAsync(CancellationToken cancellationToken = default) => AddAsync(async () =>
    {
        if (Levels is not { Level: > 0 } levels)
            throw new Refused("Material_Failed");
        await levels.AddAsync(_text, cancellationToken);
        return levels.SavedIds;
    }, cancellationToken);

    /// <summary>A word and its meaning from each line that has both, parted by a tab, an equals sign, a comma or a dash with spaces; each word once.</summary>
    public static IReadOnlyList<(string Word, string Meaning)> ReadWords(string? written)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var words = new List<(string, string)>();
        foreach (var line in (written ?? string.Empty).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var between in new[] { "\t", "=", ",", " - ", " – ", ":" })
            {
                var at = line.IndexOf(between, StringComparison.Ordinal);
                if (at <= 0)
                    continue;
                var (word, meaning) = (line[..at].Trim(), line[(at + between.Length)..].Trim());
                if (word.Length > 0 && meaning.Length > 0 && seen.Add(word))
                    words.Add((word, meaning));
                break;
            }
        }
        return words;
    }

    /// <summary>A pasted text is called by how it begins.</summary>
    public static string TitleOf(string written)
    {
        const int longest = 50;
        var first = written.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        if (first.Length <= longest)
            return first;
        var cut = first.LastIndexOf(' ', longest);
        return first[..(cut > longest / 2 ? cut : longest)].TrimEnd() + "…";
    }

    private async Task<IReadOnlyList<string>> SaveAsync(LearningResource resource, IReadOnlyList<VocabularyWord> words, CancellationToken cancellationToken) =>
        await _source.SaveAsync(_owner, resource, words, cancellationToken) is { Length: > 0 } id ? [id] : throw new Refused("Material_Failed");

    private async Task<IReadOnlyList<string>?> AddAsync(Func<Task<IReadOnlyList<string>>> adds, CancellationToken cancellationToken)
    {
        if (IsAdding)
            return null;
        (IsAdding, ErrorKey) = (true, null);
        try
        {
            return await adds();
        }
        catch (Refused refused)
        {
            ErrorKey = refused.Key;
        }
        // A request that ran out of time is cancelled too, and the learner did not leave.
        catch (Exception error) when (error is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(error, "What an activity needs could not be added.");
            ErrorKey = "Material_Failed";
        }
        finally
        {
            IsAdding = false;
        }
        return null;
    }

    private sealed class Refused(string key) : Exception(key)
    {
        public string Key { get; } = key;
    }
}
