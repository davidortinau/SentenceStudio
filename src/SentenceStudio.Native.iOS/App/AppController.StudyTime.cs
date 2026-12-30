namespace SentenceStudio.Native.iOS.App;

/// <summary>An activity that can be a step past the study time says when it was practiced.</summary>
internal interface IActivityPractice
{
    /// <summary>At least one answer was given since the page opened (for Shadowing: a sentence was played).</summary>
    bool HasPracticed { get; }

    /// <summary>The summary of a finished round is on screen.</summary>
    bool IsRoundOver { get; }
}

// A longer study time is offered after the extra practice, never before it: over the summary of a
// round, or over Study when the learner left after an answer.
internal sealed partial class AppController
{
    private NativeStudyUpgrade? _extraPractice;
    private bool _hasPracticed;
    private int? _turnsBefore;
    private int? _longerOnReturn;
    private Task _savingStudyTime = Task.CompletedTask;

    /// <summary>The offer on screen; null while there is none.</summary>
    internal NativeStudyUpgrade? StudyTimeOffer { get; private set; }

    /// <summary>A plan card opened: only one past the study time leads to an offer, and once for a visit.</summary>
    private void BeginVisit(NativePlanCard? card) => (_extraPractice, _hasPracticed, _turnsBefore) =
        (card is null ? null : NativeStudyBoard.Upgrade(Dashboard, card), false, null);

    // A quiz taken up again counts the turns of earlier visits too.
    private void NoteQuiz(NativeQuizState state)
    {
        // A quiz taken up again counts the turns of earlier visits too, and says none while it opens.
        if (state.Phase is not (NativePhase.Ready or NativePhase.Feedback or NativePhase.Summary))
            return;
        _turnsBefore = Math.Min(_turnsBefore ?? state.TotalTurns, state.TotalTurns);
        NotePractice(state.TotalTurns > _turnsBefore, state.Phase == NativePhase.Summary);
    }

    private void NotePractice(bool practiced, bool roundOver)
    {
        // Continue practice starts the count again; the answer was still given in this visit.
        _hasPracticed |= practiced;
        if (roundOver)
            ShowStudyTimeOffer();
    }

    private void ShowStudyTimeOffer()
    {
        if (!_hasPracticed || _extraPractice is not { } opened || _dashboard is null)
            return;
        _extraPractice = null;
        StudyTimeOffer = _dashboard.OfferStudyTime(opened);
    }

    internal void KeepStudyTime()
    {
        if (StudyTimeOffer is null)
            return;
        StudyTimeOffer = null;
        _dashboard?.KeepStudyTime();
        Publish();
    }

    /// <summary>
    /// Plans the longer time. It is saved at once. With the activity still open the plan is made again
    /// on the way back to Study, so the step being practiced is not replaced under it.
    /// </summary>
    internal void AcceptStudyTime()
    {
        if (StudyTimeOffer is not { } offer || _dashboard is not { } dashboard)
            return;
        StudyTimeOffer = null;
        _longerOnReturn = offer.LongerMinutes;
        _savingStudyTime = dashboard.SaveStudyTimeAsync(offer.LongerMinutes, _lifetime.Token);
        Publish();
        StudyLongerIfPending();
    }

    // Run drops an action while another is busy: these wait for its end.
    private void FollowUpIfPending()
    {
        StudyLongerIfPending();
        OpenNextStepIfPending();
    }

    private void StudyLongerIfPending()
    {
        if (_longerOnReturn is not null && !IsBusy && !IsActivityOpen && !IsQuizOpen)
            Run(StudyLongerIfAcceptedAsync);
    }

    private async Task StudyLongerIfAcceptedAsync()
    {
        if (_longerOnReturn is not { } minutes || _dashboard is null)
            return;
        _longerOnReturn = null;
        await _savingStudyTime;
        Dashboard = await _dashboard.StudyLongerAsync(minutes, _lifetime.Token);
        _dashboardPlanToast = Dashboard.PlanNotice;
    }
}
