using Microsoft.Extensions.Logging;
using SentenceStudio.Services.DailyReview;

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
    /// Sets the longer study time a step past the plan needs, then makes today's plan again: what is
    /// done stays done. The error key says why when the time could not be saved.
    /// </summary>
    public async Task<NativeDashboardState> StudyLongerAsync(int minutes, CancellationToken cancellationToken = default)
    {
        if (review is null || !TryCurrentUser(out var owner) || _stateOwner != owner
            || NativeStudyBoard.Upgrade(_state)?.LongerMinutes != minutes || _targetLanguage is not { Length: > 0 } language)
            return State;
        var before = _sessionMinutes;
        var saved = false;
        try
        {
            saved = await review.SetSessionMinutesAsync(owner, language, minutes, cancellationToken);
        }
        catch (Exception ex) when (ex is System.Data.Common.DbException)
        {
            logger.LogError(ex, "The longer study time could not be saved.");
        }
        if (!saved)
            return SetState(_state with { PlanNotice = NativeMessage.Error(NativeText.SaveFailed) }, owner);
        pendingWrites.MarkPending(owner);
        var remade = await RegenerateAsync(keepResource: true, cancellationToken);
        if (remade.Phase != NativePhase.Ready)
        {
            // Without the plan the longer time is worth nothing, and kept it would hide this offer.
            try
            {
                await review.SetSessionMinutesAsync(owner, language, before, CancellationToken.None);
                _sessionMinutes = before;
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
