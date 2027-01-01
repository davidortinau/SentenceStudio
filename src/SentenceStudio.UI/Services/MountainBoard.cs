using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.WebUI.Services;

public enum MountainView { Source, Practice, Time }

/// <summary>
/// The learner's mountain as it was left: its words, the view, what is lit and the picked word. One for each
/// learner's visit (scoped), so the card on the Library, the page and the way back from a quiz or a word show the
/// same, and the last picture stands while the words are read again. The rules are the shared ones
/// (docs/moeum.md, "Milestone 4: shared").
/// </summary>
public sealed class MountainBoard(
    IMountainWordStore store, IMountainHistoryStore histories, ILearningResourceAppStore resources, IPreferencesService preferences,
    IAppState app, ProgressCacheService progress, ILogger<MountainBoard> logger)
{
    /// <summary>What is lit when it is not one source.</summary>
    public const string NotKnown = "not-known";
    public const string Today = "today";

    private IReadOnlyList<MountainWord>? _words;
    private (string Owner, string? Language) _of;
    private Mountain? _bySource, _byPractice;
    private Task? _reading;
    private string? _studied;
    private MountainTimeline? _timeline;
    private Task? _readingTimeline;
    private bool _isReadingTimeline;
    private (IReadOnlyCollection<string> Words, IReadOnlyCollection<string> Practiced) _today = ([], []);
    private bool _isTodayAsked;

    private string? _introducedTo;

    public event Action? Changed;

    /// <summary>The Library's list has shown its introduction on this visit, so the mountain's page does not repeat it.</summary>
    public bool IsIntroductionSeen => _introducedTo is not null && _introducedTo == Owner;

    public void SeeIntroduction() => _introducedTo = Owner;

    public MountainView View { get; private set; }

    /// <summary>The view of the words as they are now: what was open before "Over time", and stands until that is drawn.</summary>
    public MountainView Now { get; private set; }

    /// <summary>The mountain over time; null when it is not read yet or not offered.</summary>
    public MountainTimeline? Timeline => Words is null ? null : _timeline;

    /// <summary>"Over time" was read for these words. Without a timeline it is not offered yet.</summary>
    public bool IsTimelineRead { get; private set; }
    public bool TimelineFailed { get; private set; }

    /// <summary>The first day it is offered, when something changes from then on; null without any date.</summary>
    public DateOnly? TimelineFrom { get; private set; }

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
                Today => MountainLight.These(_today.Words, _today.Practiced),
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
        : Now == MountainView.Source ? BySource : _byPractice ??= Mountain.ByPractice(words);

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
            {
                (_words, _bySource, _byPractice) = (words, null, null);
                ForgetTimeline();
            }
            _isTodayAsked = false;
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
        (PickedId, Failed) = (null, false);
        // Study asked for its words before the Library read any.
        if (!_isTodayAsked)
            Lit = null;
        ForgetTimeline();
    }

    private void ForgetTimeline() => (_timeline, IsTimelineRead, TimelineFailed, TimelineFrom) = (null, false, false, null);

    /// <summary>
    /// Reads the words' past for "Over time", once for the same words. What is shown before stays until it is there.
    /// </summary>
    public Task ReadTimelineAsync(TimeZoneInfo zone, DateTime nowUtc) =>
        IsTimelineRead || _words is null ? Task.CompletedTask
            : _isReadingTimeline ? _readingTimeline! : _readingTimeline = ReadTimelineOfTheseAsync(zone, nowUtc);

    private async Task ReadTimelineOfTheseAsync(TimeZoneInfo zone, DateTime nowUtc)
    {
        _isReadingTimeline = true;
        TimelineFailed = false;
        try
        {
            IReadOnlyList<MountainWord>? words;
            string owner;
            MountainHistory history;
            do
            {
                // Once more when other words came meanwhile.
                (owner, words) = (_of.Owner, _words);
                // Words of somebody who has signed out stay here until the next read: nothing more is read for them.
                if (words is null || Owner != owner)
                    return;
                history = await histories.GetMountainHistoryAsync(owner);
                if (Owner != owner)
                    return;
            }
            while (!ReferenceEquals(words, _words));
            _timeline = MountainTimeline.From(history, zone, nowUtc);
            TimelineFrom = history.Words.Min(past => past.MetAt) is { } first
                ? DateOnly.FromDateTime(TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(first, DateTimeKind.Utc), zone)).AddDays(7) : null;
            IsTimelineRead = true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The mountain over time could not be read.");
            TimelineFailed = true;
        }
        finally
        {
            _isReadingTimeline = false;
            Changed?.Invoke();
        }
    }

    /// <summary>What is lit belongs to its view; "Over time" has nothing lit and leaves the one before as it was.</summary>
    public void Show(MountainView view)
    {
        if (view == View)
            return;
        Set(() =>
        {
            View = view;
            if (view != MountainView.Time && view != Now)
                (Now, Lit, PickedId) = (view, null, null);
        });
    }

    /// <summary>Lights these words, or all again when they are lit already.</summary>
    public void Toggle(string light) => Set(() => (Lit, PickedId) = (Lit == light ? null : light, null));

    /// <summary>Lights today's words, from Study, in the view by source. Those practiced today have their mark.</summary>
    public void LightToday(IEnumerable<string> wordIds, IEnumerable<string> practicedToday) => Set(() =>
    {
        (View, Now, Lit, PickedId) = (MountainView.Source, MountainView.Source, null, null);
        _today = (wordIds.ToList(), practicedToday.ToList());
        (Lit, _isTodayAsked) = (Today, true);
    });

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
