using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;

namespace SentenceStudio.WebUI.Services;

/// <summary>What an activity without anything to work with offers to add (docs/moeum.md, "When there is nothing to work with").</summary>
public sealed class ActivityMaterialOffers(
    IActivityMaterialSource source,
    IStartStore levels,
    IStarterWordWriter starter,
    IUserProfileAppStore profiles,
    IPreferencesService preferences,
    ProgressCacheService cache,
    BlazorLocalizationService localize,
    ILogger<MaterialAdding> logger)
{
    /// <summary>Null when nobody is signed in, or when the activity is empty for another reason.</summary>
    public async Task<ActivityMaterialOffer?> OpenAsync(string route)
    {
        var owner = Owner;
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("{Route} has no signed-in learner to offer anything to.", route);
            return null;
        }
        try
        {
            var adding = await MaterialAdding.OpenAsync(source, levels, starter, owner, route, (await profiles.GetByIdAsync(owner))?.NativeLanguage, localize.Get, logger);
            return adding is null || !IsStill(owner) ? null : new(this, owner, adding);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "What {Route} needs could not be read.", route);
            return null;
        }
    }

    private string Owner => preferences.Get(ActiveProfile.PreferenceKey, string.Empty);

    internal bool IsStill(string owner) => Owner == owner;

    internal void Refused() => logger.LogWarning("Nothing was added for an activity: its learner is no longer signed in.");

    internal void Failed(Exception error) => logger.LogError(error, "What an activity needs could not be added.");

    /// <summary>The Library, Study and the mountain count again.</summary>
    internal void Added() => cache.InvalidateAll();
}

/// <summary>One empty page's offer, for the learner it was opened for. It keeps what was typed.</summary>
public sealed class ActivityMaterialOffer
{
    private readonly ActivityMaterialOffers _offers;
    private readonly string _owner;

    internal ActivityMaterialOffer(ActivityMaterialOffers offers, string owner, MaterialAdding adding) => (_offers, _owner, Adding) = (offers, owner, adding);

    public MaterialAdding Adding { get; }

    public bool IsAdding { get; private set; }

    /// <summary>Why the last try added nothing.</summary>
    public string? ErrorKey { get; private set; }

    /// <summary>What was made, or null: nothing was, or it is being added already.</summary>
    public async Task<IReadOnlyList<string>?> AddAsync(Func<MaterialAdding, Task<IReadOnlyList<string>?>> add)
    {
        if (IsAdding)
            return null;
        (IsAdding, ErrorKey) = (true, null);
        try
        {
            if (!_offers.IsStill(_owner))
            {
                _offers.Refused();
                ErrorKey = "Vocabulary_NoActiveProfile";
                return null;
            }
            // Hundreds of rows: in MAUI this is the thread that draws.
            var made = await Task.Run(() => add(Adding));
            if (made is not { Count: > 0 })
            {
                ErrorKey = Adding.ErrorKey ?? "Material_Failed";
                return null;
            }
            if (!_offers.IsStill(_owner))
            {
                _offers.Refused();
                return null;
            }
            _offers.Added();
            return made;
        }
        catch (Exception ex)
        {
            _offers.Failed(ex);
            ErrorKey = "Material_Failed";
            return null;
        }
        finally
        {
            IsAdding = false;
        }
    }
}
