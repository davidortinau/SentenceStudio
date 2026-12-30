using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.WebUI.Services;

/// <summary>A step past the study time, and the longer time that would plan it.</summary>
public sealed record StudyTimeUpgrade(string Owner, string Language, string StepId, PlanActivityType Activity, int StepMinutes, int Minutes, int LongerMinutes);

/// <summary>
/// Offers a longer study time after the extra practice, never before it: over the summary of a round,
/// or over Study when the learner left after an answer. The Study page says which step it opened, the
/// activity when it was practiced, and the layout shows the offer (StudyTimeOfferDialog). One for each
/// circuit or app; when it was shown and turned down is kept with the learner's other choices
/// (<see cref="StudyTimeOffer"/>).
/// </summary>
public sealed class StudyTimeVisit(IPreferencesService preferences, IUserProfileAppStore profiles, IServiceProvider services, ILogger<StudyTimeVisit> logger)
{
    private StudyTimeUpgrade? _opened;
    private bool _hasPracticed;
    private StudyTimeUpgrade? _offer;
    private (StudyTimeUpgrade Offer, Task<bool> Saved)? _accepted;

    /// <summary>
    /// The offer on screen; null while there is none. In the MAUI apps this outlives a sign-out, and
    /// one learner's offer is nothing to the next.
    /// </summary>
    public StudyTimeUpgrade? Offer => _offer is { } offer && IsSignedIn(offer.Owner) ? offer : null;

    /// <summary>The offer came or went.</summary>
    public event Action? Changed;

    /// <summary>The longer time was accepted; Study, when it is on screen, makes the plan again.</summary>
    public event Action? Accepted;

    /// <summary>A plan step was opened from Study: only one past the study time leads to an offer, and once for a visit.</summary>
    public void Open(StudyTimeUpgrade? upgrade) => (_opened, _hasPracticed) = (upgrade, false);

    /// <summary>An answer was given in the activity (for Shadowing: a sentence was played).</summary>
    public void Practiced(string? planItemId) => _hasPracticed |= _opened is { } opened && opened.StepId == planItemId;

    /// <summary>The summary of a round is on screen.</summary>
    public void RoundOver(string? planItemId)
    {
        if (_opened?.StepId == planItemId)
            Show();
    }

    /// <summary>Study is on screen again. The visit ends here, with or without an answer in it.</summary>
    public void Returned()
    {
        Show();
        _opened = null;
    }

    private void Show()
    {
        if (!_hasPracticed || _opened is not { } opened)
            return;
        _opened = null;
        if (!IsActive(opened.Owner))
            return;
        var (key, today) = (StudyTimeOffer.Key(opened.Owner, opened.Language), Today());
        var kept = StudyTimeOffer.Read(preferences.Get(key, string.Empty));
        if (!kept.MayShow(today))
            return;
        preferences.Set(key, (kept with { ShownOn = today }).ToString());
        _offer = opened;
        Changed?.Invoke();
    }

    /// <summary>The learner keeps the study time they have.</summary>
    public void Keep()
    {
        if (Offer is not { } offer)
            return;
        _offer = null;
        if (IsActive(offer.Owner))
        {
            var key = StudyTimeOffer.Key(offer.Owner, offer.Language);
            preferences.Set(key, (StudyTimeOffer.Read(preferences.Get(key, string.Empty)) with { KeptOn = Today() }).ToString());
        }
        Changed?.Invoke();
    }

    /// <summary>
    /// Takes the longer time. It is saved at once; the plan is made again on Study, so a step still
    /// being practiced is not replaced under it.
    /// </summary>
    public async Task AcceptAsync()
    {
        if (Offer is not { } offer)
            return;
        _offer = null;
        var saving = SaveAsync(offer, offer.LongerMinutes);
        _accepted = (offer, saving);
        Changed?.Invoke();
        await saving;
        Accepted?.Invoke();
    }

    /// <summary>
    /// The accepted time that today's plan does not have yet, and whether it was saved; null when there
    /// is none, or while it is being saved (<see cref="Accepted"/> follows). Answers once.
    /// </summary>
    public (StudyTimeUpgrade Offer, bool Saved)? TakeAccepted(string owner)
    {
        if (_accepted is not { Saved.IsCompletedSuccessfully: true } accepted || accepted.Offer.Owner != owner)
            return null;
        _accepted = null;
        return (accepted.Offer, accepted.Saved.Result);
    }

    /// <summary>Puts the earlier time back when the plan could not be made for the longer one; kept, it would hide the offer.</summary>
    public Task<bool> PutBackAsync(StudyTimeUpgrade offer) => SaveAsync(offer, offer.Minutes);

    private async Task<bool> SaveAsync(StudyTimeUpgrade offer, int minutes)
    {
        try
        {
            if (IsActive(offer.Owner) && await profiles.SetLanguageSettingAsync(offer.Owner, offer.Language, LearnerSettings.SessionMinutes,
                    minutes.ToString(CultureInfo.InvariantCulture)))
                return true;
            logger.LogError("The study time was not saved.");
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "The study time could not be saved.");
        }
        return false;
    }

    private bool IsSignedIn(string owner) =>
        string.Equals(preferences.Get(SentenceStudio.Services.ActiveProfile.PreferenceKey, string.Empty), owner, StringComparison.Ordinal);

    private bool IsActive(string owner)
    {
        if (IsSignedIn(owner))
            return true;
        logger.LogWarning("The study time offer was dropped: its learner is no longer signed in.");
        return false;
    }

    // A date context keeps the day it was made on, and the app can stay open past midnight.
    private DateOnly Today() => services.GetRequiredService<IPlanDateContext>().UserLocalDate;
}
