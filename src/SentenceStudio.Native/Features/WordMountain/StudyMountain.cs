using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native.Features.WordMountain;

/// <summary>
/// Today's mountain on Study without a screen, the same on the native heads: whose words it shows follows from
/// Study's state, and they are read off the UI thread whenever that changes. The last words of the same learner and
/// language stand while they are read again. Changes are raised on the thread that made them.
/// </summary>
internal class StudyMountain(IServiceScopeFactory scopes, DeviceUserScopeProvider userScope, IPreferencesService preferences,
    ILogger<StudyMountain> logger) : IDisposable
{
    private readonly CancellationTokenSource _lifetime = new();
    private TodaysWords? _words;
    private MountainFilled? _filled;
    private (string Owner, string? Language, NativeDashboardMode Mode) _of;
    private (TodaysWords Words, MountainFilled Filled, double Width, double Height, TodaysMountain? Mountain)? _made;
    private long _reading;
    private bool _disposed;

    internal event Action? Changed;

    /// <summary>There are words to show, where there is room.</summary>
    internal bool HasWords => _words is { Words.Count: > 0 };

    /// <summary>All of today's words, shown or not: a tap lights them in the Library (<see cref="MountainBrowser.LightWords"/>).</summary>
    internal IEnumerable<string> WordIds => _words?.Words.Select(word => word.Id) ?? [];

    /// <summary>Those of them practiced today, for the same tap.</summary>
    internal IEnumerable<string> PracticedIds => _words?.PracticedToday ?? Enumerable.Empty<string>();

    /// <summary>The words of the focus in use: none while the plan loads, when it failed or is missing, and for a new learner.</summary>
    internal static TodaysSet SetOf(NativeDashboardState state)
    {
        if (state.IsNewUser)
            return TodaysSet.None;
        if (state.Mode == NativeDashboardMode.ChooseOwn)
            return state.ChooseOwn is { ErrorKey: null, SelectedResourceIds.IsDefaultOrEmpty: false } chosen
                ? TodaysSet.SelfStudy(chosen.SelectedResourceIds) : TodaysSet.None;
        var cards = state.Cards.IsDefault ? [] : state.Cards;
        return TodaysSet.Guided(state.Phase == NativePhase.Ready && cards.Length > 0,
            cards.SelectMany(card => card.FocusVocabularyIds.IsDefault ? [] : card.FocusVocabularyIds), state.DailyReview,
            NativeStudyBoard.GuidedContent(cards).ResourceIds);
    }

    /// <summary>Study's state changed, a session ended or a sync brought something: the words are read again.</summary>
    internal async Task FollowAsync(string? owner, NativeDashboardState state)
    {
        if (_disposed)
            return;
        var reading = Interlocked.Increment(ref _reading);
        var set = owner is not null && Trusted(owner) ? SetOf(state) : TodaysSet.None;
        // While a load runs the language is not known, and nothing is shown.
        var of = (owner ?? string.Empty, state.TargetLanguage, state.Mode);
        if (set.IsEmpty || of != _of)
            Show(null, null);
        _of = of;
        if (set.IsEmpty)
            return;
        bool IsLate() => reading != Volatile.Read(ref _reading) || _disposed;
        try
        {
            var (words, day) = await OffUiAsync(async () =>
            {
                using var scope = scopes.CreateScope();
                var date = scope.ServiceProvider.GetRequiredService<IPlanDateContext>();
                return (await scope.ServiceProvider.GetRequiredService<ITodaysMountainStore>()
                    .GetTodaysWordsAsync(owner!, set, date, _lifetime.Token), date.UserLocalDate);
            });
            if (!IsLate())
                Show(Trusted(owner!) ? words : null, MountainFilled.Read(preferences.Get(MountainFilled.PreferenceKey(owner!), string.Empty), day));
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex)
        {
            // The rest of Study does not need them.
            logger.LogWarning(ex, "Today's words could not be read for the small mountain.");
            if (!IsLate())
                Show(null, null);
        }
    }

    private void Show(TodaysWords? words, MountainFilled? filled)
    {
        if (words is null && _words is null)
            return;
        // Read again with nothing new: the mountain that stands stays the same one.
        if (words is not null && _words is { } last && filled?.ToStored() == _filled?.ToStored() && words.StartUtc == last.StartUtc
            && words.PracticedToday.SetEquals(last.PracticedToday) && words.Words.SequenceEqual(last.Words) && words.BecameKnown.SequenceEqual(last.BecameKnown)
            && words.PracticedBefore.Count == last.PracticedBefore.Count && !words.PracticedBefore.Except(last.PracticedBefore).Any())
            return;
        (_words, _filled) = (words, filled);
        if (words is null)
            _made = null;
        Changed?.Invoke();
    }

    /// <summary>The mountain for a room, the same object until its words, what was filled in or the room change; null draws nothing.</summary>
    internal TodaysMountain? In(double width, double height)
    {
        if (_words is not { } words || _filled is not { } filled)
            return null;
        if (_made is not { } made || made.Words != words || made.Filled != filled || made.Width != width || made.Height != height)
            _made = made = (words, filled, width, height, TodaysMountain.For(words, width, height, filled));
        return made.Mountain;
    }

    /// <summary>Its marks and its filling-in have been shown: on this device they are not again today.</summary>
    internal void KeepFilled(TodaysMountain mountain)
    {
        if (_filled is not { } filled || mountain.Filling.Count + mountain.Marking.Count == 0 || !Trusted(_of.Owner))
            return;
        _filled = filled.With(mountain);
        preferences.Set(MountainFilled.PreferenceKey(_of.Owner), _filled.ToStored());
        Changed?.Invoke();
    }

    private bool Trusted(string owner) => userScope.TryGetUserProfileId(out var active) && active == owner;

    /// <summary>Store work on a pool thread; a head comes back to its UI thread before the state changes.</summary>
    protected virtual Task<T> OffUiAsync<T>(Func<Task<T>> work) => Task.Run(work, _lifetime.Token);

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        Changed = null;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
