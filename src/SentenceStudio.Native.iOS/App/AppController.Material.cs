using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.Native.iOS.App;

/// <summary>An activity that has nothing to work with: the learner brings it in there, and the activity goes on with it.</summary>
internal sealed partial class AppController
{
    private object? _materialFor;
    private MaterialAdding? _material;
    private bool _isMaterialKnown;

    internal bool IsAddingMaterial { get; private set; }

    /// <summary>
    /// What can be added for the empty page <paramref name="shown"/>; null when it is empty for another reason. Not
    /// known until it was read, which the first call starts.
    /// </summary>
    internal (bool Known, MaterialAdding? Adding) MaterialFor(object shown, string route)
    {
        if (ReferenceEquals(_materialFor, shown))
            return (_isMaterialKnown, _material);
        (_materialFor, _material, _isMaterialKnown) = (shown, null, false);
        ReadAsync().Observe(error =>
        {
            _logger?.LogError(error, "What an empty activity needs could not be read.");
            if (ReferenceEquals(_materialFor, shown))
                _isMaterialKnown = true;
            Publish();
        });
        return (false, null);

        async Task ReadAsync()
        {
            MaterialAdding? found = null;
            if (_services is { Provider: var provider } && provider.GetRequiredService<NativeActivityOwner>().TryCurrent(out var owner))
            {
                var profile = await provider.GetRequiredService<IUserProfileStore>().GetByIdAsync(owner);
                found = await MaterialAdding.OpenAsync(provider.GetRequiredService<IActivityMaterialSource>(), provider.GetRequiredService<IStartStore>(),
                    provider.GetService<IStarterWordWriter>(), owner, route, profile?.NativeLanguage, Text, provider.GetRequiredService<ILogger<MaterialAdding>>(), _lifetime.Token);
            }
            if (_disposed || !ReferenceEquals(_materialFor, shown))
                return;
            (_material, _isMaterialKnown) = (found, true);
            Publish();
        }
    }

    /// <summary>Adds it, and opens the activity again with what was made, when its empty page is still there.</summary>
    internal void AddMaterial(Func<MaterialAdding, CancellationToken, Task<IReadOnlyList<string>?>> add)
    {
        if (IsAddingMaterial || _material is not { } adding || _materialFor is not { } shown)
            return;
        IsAddingMaterial = true;
        Publish();
        AddAsync().Observe(error => _logger?.LogError(error, "An activity could not go on with what was added for it."));

        async Task AddAsync()
        {
            IReadOnlyList<string>? made;
            try
            {
                made = await Task.Run(() => add(adding, _lifetime.Token));
            }
            finally
            {
                IsAddingMaterial = false;
                Publish();
            }
            if (_disposed || made is null)
                return;
            ReloadStudyOfNewLearner();
            RefreshLibraryCounts();
            RefreshResourceCount();
            if (Vocabulary is { } vocabulary)
                await vocabulary.ReloadAsync();
            if (Resources is { } resources)
                RunResources(resources.LoadListAsync);
            if (!ReferenceEquals(_materialFor, shown))
                return;
            (_materialFor, _material) = (null, null);
            await GoOnWithAsync(shown, [.. made]);
            Publish();
        }
    }

    private async Task GoOnWithAsync(object shown, ImmutableArray<string> made)
    {
        if (made.IsEmpty || _services is null)
            return;
        if (ReferenceEquals(shown, ResourcePicker))
            PickResource(made[0]);
        else if (_activity is { } page && ReferenceEquals(shown, page) && _activityLaunch is { } launch && !_activityPopPending)
        {
            await page.ExitAsync(_lifetime.Token);
            if (!ReferenceEquals(_activity, page) || _activityPopPending)
                return;
            // A plan step keeps its own resource, which its row is checked against.
            StartActivity(launch.IsPlanItem ? launch : launch with
            {
                ResourceIds = NativeActivityCatalog.TakesResourceList(launch.Route) ? made : [made[0]], TimerResourceId = made[0],
            });
        }
        else if (_quizLaunch is { PlanItemId.Length: > 0 } step && ReferenceEquals(shown, step))
            await StartQuizAsync(step);
        else if (_quizLaunch is { } quiz && ReferenceEquals(shown, quiz)
            && await _services.Provider.GetRequiredService<NativeQuizLaunchService>()
                .CreateChooseOwnAsync(quiz.UserId, made, quiz.SkillId, cancellationToken: _lifetime.Token) is { } again
            && ReferenceEquals(shown, _quizLaunch))
            await StartQuizAsync(again);
    }
}
