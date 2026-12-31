using AndroidX.Compose;
using SentenceStudio.Native;

namespace SentenceStudio.Native.Android;

/// <summary>
/// A longer study time is offered after the extra practice, never before it (iOS
/// AppController.StudyTime): over the summary of a round, or over Study when the learner left after an
/// answer. Everything here runs on the UI thread, with the state it reads.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private NativeStudyUpgrade? _extraPractice;
    private bool _hasPracticed;
    private int? _turnsBefore;
    private int? _longerOnReturn;
    private Task _savingStudyTime = Task.CompletedTask;

    /// <summary>The offer on screen; null while there is none.</summary>
    private NativeStudyUpgrade? _studyTimeOffer;

    /// <summary>Another account starts afresh. A time already accepted is saved, for the learner who accepted it.</summary>
    private void ResetStudyTime()
    {
        BeginVisit(null);
        _studyTimeOffer = null;
        _longerOnReturn = null;
    }

    /// <summary>A plan card opened: only one past the study time leads to an offer, and once for a visit.</summary>
    private void BeginVisit(NativePlanCard? card) => (_extraPractice, _hasPracticed, _turnsBefore) =
        (card is null ? null : NativeStudyBoard.Upgrade(Dashboard, card), false, null);

    /// <summary>
    /// Whether the open activity was practiced (for Shadowing: a sentence was played) and whether the
    /// summary of a round is up. The presenter's own state: what is drawn can still be the last visit's.
    /// </summary>
    private void NoteActivityPractice()
    {
        if (_extraPractice is null || Destination != NativeDestination.Activity)
            return;
        switch (_activityRoute)
        {
            case NativeActivityCatalog.Cloze when _cloze?.State is { } cloze:
                NotePractice(!cloze.Results.IsDefaultOrEmpty, cloze.Phase == NativePhase.Summary);
                break;
            case NativeActivityCatalog.Writing when _writing?.State is { } writing:
                NotePractice(writing.GradedCount > 0, writing.Phase == NativePhase.Summary);
                break;
            case NativeActivityCatalog.Translation when _translation?.State is { } translation:
                NotePractice(!translation.Sentences.IsEmpty, translation.Phase == NativePhase.Summary);
                break;
            case NativeActivityCatalog.Shadowing when _shadowing?.State is { } shadowing:
                NotePractice(shadowing.IsPlaying, roundOver: false);
                break;
        }
    }

    // A quiz taken up again counts the turns of earlier visits too, and says none while it opens.
    private void NoteQuiz(NativeQuizState state)
    {
        if (state.Phase is not (NativePhase.Ready or NativePhase.Feedback or NativePhase.Summary)
            || state.Destination == NativeDestination.TodaysPlan)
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
        _studyTimeOffer = _dashboard.OfferStudyTime(opened);
    }

    private void KeepStudyTime()
    {
        if (_studyTimeOffer is null)
            return;
        Publish(() => _studyTimeOffer = null);
        _dashboard?.KeepStudyTime();
    }

    /// <summary>
    /// Plans the longer time. It is saved at once. With the activity still open the plan is made again
    /// on the way back to Study, so the step being practiced is not replaced under it.
    /// </summary>
    private void AcceptStudyTime()
    {
        if (_studyTimeOffer is not { } offer || _dashboard is not { } dashboard)
            return;
        _longerOnReturn = offer.LongerMinutes;
        _savingStudyTime = dashboard.SaveStudyTimeAsync(offer.LongerMinutes, _lifetime.Token);
        Publish(() => _studyTimeOffer = null);
        if (Destination is NativeDestination.Dashboard or NativeDestination.TodaysPlan)
            Execute(StudyLongerIfAcceptedAsync);
    }

    private async Task StudyLongerIfAcceptedAsync(CancellationToken cancellationToken)
    {
        if (_longerOnReturn is not { } minutes || _dashboard is not { } dashboard)
            return;
        _longerOnReturn = null;
        await _savingStudyTime;
        await dashboard.StudyLongerAsync(minutes, cancellationToken);
    }

    /// <summary>Study is read again after a quiz or an activity; then an accepted study time makes the plan again, or one is offered.</summary>
    private async Task ReturnToStudyAsync(CancellationToken cancellationToken)
    {
        if (_dashboard is null)
            return;
        await _dashboard.ReturnAsync(cancellationToken);
        await StudyLongerIfAcceptedAsync(cancellationToken);
        Publish(ShowStudyTimeOffer);
    }

    /// <summary>Closing it another way than by its buttons keeps the time, too.</summary>
    private ComposableNode? StudyTimeDialog()
    {
        if (_studyTimeOffer is not { } offer)
            return null;
        const string key = "native.study.time-offer";
        var activity = offer.Card.TitleKey is { } titleKey ? Localize(titleKey) : offer.Card.Title;
        TextButton Choice(string id, string label, Action action)
        {
            var button = new TextButton(action, enabled: true)
            {
                Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag($"{key}.{id}"),
            };
            button.Add(new Text(label));
            return button;
        }
        return new AndroidX.Compose.AlertDialog(KeepStudyTime)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag(key)),
            Title = new Text(StudyFormat("Study_TimeOfferTitle", activity)),
            Text = new Text(StudyFormat("Study_TimeOfferBody", offer.Minutes, offer.Card.EstimatedMinutes, offer.LongerMinutes)),
            ConfirmButton = Choice("longer", StudyFormat("Study_TimeOfferAccept", offer.LongerMinutes), AcceptStudyTime),
            DismissButton = Choice("keep", StudyFormat("Study_TimeOfferKeep", offer.Minutes), KeepStudyTime),
        };
    }

    // ---- The next step of the plan ------------------------------------------------------------

    /// <summary>The first step of today's plan still to do besides the one on screen; null with no plan or nothing left.</summary>
    private NativePlanCard? NextPlanStep() => Dashboard.Cards.IsDefaultOrEmpty ? null : Dashboard.Cards.FirstOrDefault(card =>
        !card.IsExtra && !card.IsCompleted && NativeActivityCatalog.ForPlanType(card.Activity)?.Route != _activityRoute);

    /// <summary>Leaves the activity as Back does, and opens the step once its minutes are saved and the plan is read again.</summary>
    private void OpenNextPlanStep(NativePlanCard card) => ExitActivityToDashboard(card.Id);
}
