using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.WebUI.Services;

public enum MountainView { Source, Practice }

/// <summary>
/// The learner's mountain as it was left: its words, the view, what is lit and the picked word. One for each
/// learner's visit (scoped), so the card on the Library, the page and the way back from a quiz or a word show the
/// same, and the last picture stands while the words are read again. The rules are the shared ones
/// (docs/moeum.md, "Milestone 4: shared").
/// </summary>
public sealed class MountainBoard(
    IMountainWordStore store, ILearningResourceAppStore resources, IPreferencesService preferences,
    IAppState app, ProgressCacheService progress, ILogger<MountainBoard> logger)
{
    /// <summary>What is lit when it is not one source.</summary>
    public const string NotKnown = "not-known";

    private IReadOnlyList<MountainWord>? _words;
    private (string Owner, string? Language) _of;
    private Mountain? _bySource, _byPractice;
    private Task? _reading;
    private string? _studied;

    public event Action? Changed;

    public MountainView View { get; private set; }

    /// <summary>A kind of <see cref="WordSources"/>, <see cref="WordSources.Unsorted"/>, <see cref="NotKnown"/>, or null for every word.</summary>
    public string? Lit
    {
        get;
        private set
        {
            if (field == value)
                return;
            field = value;
            Light = value switch
            {
                null => MountainLight.All,
                NotKnown => MountainLight.NotKnown,
                WordSources.Unsorted => MountainLight.Of(null),
                _ => MountainLight.Of(value),
            };
        }
    }

    /// <summary>The language the words are in, as the Vocabulary list's filter names it.</summary>
    public string? Language => SentenceStudio.Data.TargetLanguageScope.Normalize(_of.Language);

    public string? PickedId { get; private set; }

    /// <summary>A read is under way. False by the time <see cref="Changed"/> says how it ended.</summary>
    public bool IsReading { get; private set; }

    /// <summary>The last read failed. What was read before is still shown.</summary>
    public bool Failed { get; private set; }

    /// <summary>The words in the order of the view; null before the first read.</summary>
    public Mountain? Mountain => Words is not { } words ? null
        : View == MountainView.Source ? BySource : _byPractice ??= Mountain.ByPractice(words);

    /// <summary>The words by source, whatever the view, for the small picture.</summary>
    public Mountain? BySource => Words is not { } words ? null : _bySource ??= Mountain.BySource(words);

    /// <summary>The same object until something else is lit.</summary>
    public MountainLight Light { get; private set; } = MountainLight.All;

    public int Picked => PickedId is { } id && Mountain is { } mountain ? mountain.IndexOf(id) : -1;

    // In the MAUI apps this outlives a sign-out, and everywhere a change of the language studied: neither
    // another learner's words nor another language's are shown until the next read.
    private IReadOnlyList<MountainWord>? Words => _of.Owner == Owner && (Studied is not { } now || (_studied ?? now) == now) ? _words : null;

    /// <summary>The language the app last saved for the learner; null while it has not looked.</summary>
    private string? Studied => app.CurrentUserProfile is { } profile && profile.Id == Owner ? profile.TargetLanguage : null;

    private string Owner => preferences.Get(ActiveProfile.PreferenceKey, string.Empty);

    /// <summary>Reads the words; a second call while one runs waits for that one.</summary>
    public Task RefreshAsync() => IsReading ? JoinAsync(_reading!) : _reading = ReadAsync();

    /// <summary>The read that is running may have begun for another learner or language.</summary>
    private async Task JoinAsync(Task reading)
    {
        await reading;
        if (Words is null && !Failed && !string.IsNullOrWhiteSpace(Owner))
            await RefreshAsync();
    }

    private async Task ReadAsync()
    {
        var owner = Owner;
        IsReading = true;
        try
        {
            if (_of.Owner != owner)
                Forget();
            if (string.IsNullOrWhiteSpace(owner))
            {
                logger.LogWarning("The mountain was not read: no signed-in learner.");
                return;
            }
            var of = (owner, await resources.GetTargetLanguageAsync(owner));
            // Another language's words are not shown while this one's are read.
            if (_of != of)
                Forget();
            (_of, _studied) = (of, Studied);
            var words = await store.GetMountainWordsAsync(owner);
            if (Owner != owner)
            {
                Forget();
                return;
            }
            Failed = false;
            // The same words are the same mountain, and its picture is not sent again.
            if (_words is null || !_words.SequenceEqual(words))
                (_words, _bySource, _byPractice) = (words, null, null);
            // What is lit or picked may have gone: the last of a source, or a deleted word.
            if (PickedId is not null && Picked < 0)
                PickedId = null;
            if (Lit is not null && Mountain!.Count(Light).Met == 0)
                Lit = null;
            // Study's header counts the same words and is kept for some minutes.
            if (progress.GetVocabSummary(of.Item2) is { } kept && kept.Met != words.Count)
                progress.InvalidateVocabSummary();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The words of the mountain could not be read.");
            Failed = true;
        }
        finally
        {
            IsReading = false;
            Changed?.Invoke();
        }
    }

    private void Forget()
    {
        (_words, _bySource, _byPractice, _of) = (null, null, null, default);
        (Lit, PickedId, Failed) = (null, null, false);
    }

    /// <summary>What is lit belongs to its view.</summary>
    public void Show(MountainView view)
    {
        if (view != View)
            Set(() => (View, Lit, PickedId) = (view, null, null));
    }

    /// <summary>Lights these words, or all again when they are lit already.</summary>
    public void Toggle(string light) => Set(() => (Lit, PickedId) = (Lit == light ? null : light, null));

    /// <summary>The word of a dot; none for -1.</summary>
    public void Pick(int index) => Set(() =>
        PickedId = Mountain is { } mountain && index >= 0 && index < mountain.Words.Count ? mountain.Words[index].Id : null);

    /// <summary>The next (1) or previous (-1) lit word.</summary>
    public void Step(int by)
    {
        if (Mountain is { } mountain)
            Pick(mountain.Step(Picked, by, Light));
    }

    /// <summary>The first lit word, at the bottom, or the last one.</summary>
    public void PickEnd(bool last)
    {
        if (Mountain is { } mountain)
            Pick(mountain.Step(-1, last ? -1 : 1, Light));
    }

    private void Set(Action change)
    {
        change();
        Changed?.Invoke();
    }
}
