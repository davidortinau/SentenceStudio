using Microsoft.Extensions.Logging;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.Native;

// Daily Review on the Study screen, and the steps past the study time (docs/daily-review-plan.md).
public sealed partial class NativeDashboardPresenter
{
    private DailyReviewDay? _dailyReview;
    private int _sessionMinutes;

    /// <summary>Read after the plan, since a finished plan is what offers the quick pass. A failure leaves the lines out.</summary>
    private async Task LoadDailyReviewAsync(string owner, CancellationToken cancellationToken)
    {
        if (review is null)
            return;
        try
        {
            var day = await review.ReadAsync(owner, cancellationToken);
            var minutes = _targetLanguage is { Length: > 0 } language
                ? await review.SessionMinutesAsync(owner, language, cancellationToken) : 0;
            // The owner may have changed while this read: another owner's words are never kept.
            if (!TryCurrentUser(out var current) || current != owner)
                return;
            (_dailyReview, _sessionMinutes) = (day, minutes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Native Study could not read Daily Review.");
            (_dailyReview, _sessionMinutes) = (null, 0);
        }
    }

    /// <summary>
    /// The longer study time to offer once <paramref name="card"/>, a step past the study time, was
    /// practiced. Null when it is no such step, when nothing longer is offered, when it was offered
    /// today, or when the learner kept their time in the last two weeks. An offer returned is one shown.
    /// </summary>
    public NativeStudyUpgrade? OfferStudyTime(NativeStudyUpgrade? opened)
    {
        if (opened is null || review is null || Offer(out var key, out var today) is not { } offer || !offer.MayShow(today))
            return null;
        preferences.Set(key, (offer with { ShownOn = today }).ToString());
        // The current user is the one whose offer this is: Offer answers for no one else.
        _offered = (_stateOwner!, opened.LongerMinutes);
        return opened;
    }

    /// <summary>The learner keeps the study time they have.</summary>
    public void KeepStudyTime()
    {
        _offered = null;
        if (Offer(out var key, out var today) is { } offer)
            preferences.Set(key, (offer with { KeptOn = today }).ToString());
    }

    private (string Owner, int Minutes)? _offered;

    private StudyTimeOffer? Offer(out string key, out DateOnly today)
    {
        (key, today) = (string.Empty, default);
        if (!TryCurrentUser(out var owner) || _stateOwner != owner || _targetLanguage is not { Length: > 0 } language)
            return null;
        using var lease = plans.ForOwner(owner);
        (key, today) = (StudyTimeOffer.Key(owner, language), lease.LocalDate);
        return StudyTimeOffer.Read(preferences.Get(key, string.Empty));
    }

    /// <summary>Who accepted a longer time that is saved while the plan is still the earlier one's, that time, and the earlier.</summary>
    private (string Owner, int Minutes, int Before)? _savedLonger;

    /// <summary>
    /// Saves the longer study time a step past the plan needs; the plan is made again by
    /// <see cref="StudyLongerAsync"/>. False when it is no time that was offered, or was not saved.
    /// </summary>
    public async Task<bool> SaveStudyTimeAsync(int minutes, CancellationToken cancellationToken = default)
    {
        if (review is null || !TryCurrentUser(out var owner) || _stateOwner != owner
            || _offered != (owner, minutes) && NativeStudyBoard.Upgrade(_state)?.LongerMinutes != minutes
            || _targetLanguage is not { Length: > 0 } language)
            return false;
        var before = _sessionMinutes;
        try
        {
            if (!await review.SetSessionMinutesAsync(owner, language, minutes, cancellationToken))
                return false;
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException)
        {
            logger.LogError(ex, "The longer study time could not be saved.");
            return false;
        }
        pendingWrites.MarkPending(owner);
        (_offered, _savedLonger) = (null, (owner, minutes, before));
        return true;
    }

    /// <summary>
    /// Sets the longer study time, unless it is saved already, then makes today's plan again: what is
    /// done stays done. The error key says why when the time could not be saved.
    /// </summary>
    public async Task<NativeDashboardState> StudyLongerAsync(int minutes, CancellationToken cancellationToken = default)
    {
        if (review is null || !TryCurrentUser(out var owner) || _stateOwner != owner || _targetLanguage is not { Length: > 0 } language)
            return State;
        if (_savedLonger is not { } saved || (saved.Owner, saved.Minutes) != (owner, minutes))
        {
            if (_offered != (owner, minutes) && NativeStudyBoard.Upgrade(_state)?.LongerMinutes != minutes)
                return State;
            if (!await SaveStudyTimeAsync(minutes, cancellationToken) || _savedLonger is not { } now)
                return SetState(_state with { PlanNotice = NativeMessage.Error(NativeText.SaveFailed) }, owner);
            saved = now;
        }
        _savedLonger = null;
        var remade = await RegenerateAsync(keepResource: true, cancellationToken);
        if (remade.Phase != NativePhase.Ready)
        {
            // Without the plan the longer time is worth nothing, and kept it would hide this offer.
            try
            {
                await review.SetSessionMinutesAsync(owner, language, saved.Before, CancellationToken.None);
                _sessionMinutes = saved.Before;
            }
            catch (Exception ex) when (ex is System.Data.Common.DbException)
            {
                logger.LogError(ex, "The earlier study time could not be put back.");
            }
        }
        return remade;
    }

    /// <summary>"Not today": the quick pass is not offered again until tomorrow.</summary>
    public async Task<NativeDashboardState> DeclineQuickPassAsync(CancellationToken cancellationToken = default)
    {
        if (review is null || !TryCurrentUser(out var owner) || _stateOwner != owner)
            return State;
        if (!await review.DeclineQuickPassAsync(owner, cancellationToken))
        {
            logger.LogError("The quick pass could not be put off.");
            return SetState(_state with { PlanNotice = NativeMessage.Error(NativeText.SaveFailed) }, owner);
        }
        pendingWrites.MarkPending(owner);
        await LoadDailyReviewAsync(owner, cancellationToken);
        return SetState(_state, owner);
    }
}
