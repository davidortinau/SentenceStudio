using Microsoft.Extensions.Logging;
using SentenceStudio.Services;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Services.Progress;

namespace SentenceStudio.WebUI.Shared.DailyReview;

// The finish screen: there at once, and its lines about today when they have been written.
public sealed partial class DailyReviewActivity
{
    /// <summary>The lines about today are waited for this long; then the rules' own words stand.</summary>
    private TimeSpan NoteLimit { get; set; } = TimeSpan.FromSeconds(15);

    private DailyReviewSession? finished;
    private DailyReviewFinish? finish;
    private string? note;

    /// <summary>What today's plan still holds after this, for the button that goes on to it; null outside the day's session.</summary>
    private DailyPlanItem? nextStep;

    // Once for each finished session; Conjugation has one a round.
    private void MakeFinish(DailyReviewSession session)
    {
        if (!session.State.Finished)
        {
            (finished, finish, note, nextStep) = (null, null, null, null);
            return;
        }
        if (ReferenceEquals(finished, session) || leaving)
            return;
        (finished, finish, note, nextStep) = (session, null, null, null);
        FinishAsync(runner!, session).Observe(ex => Logger.LogError(ex, "The finish screen of {Mode} was not shown.", Mode));
    }

    private async Task FinishAsync(DailyReviewRunner active, DailyReviewSession session)
    {
        bool Gone() => leaving || !ReferenceEquals(finished, session);
        try
        {
            var following = await ReadNextStepAsync();
            var made = await active.FinishAsync(Text, lifetime.Token);
            if (Gone())
                return;
            (nextStep, finish) = (following, made);
            StateHasChanged();
            if (made is null)
                return;
            var written = made.Feedback;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);
            limit.CancelAfter(NoteLimit);
            try
            {
                written = await active.WriteNoteAsync(made, Text, limit.Token).WaitAsync(limit.Token);
                if (written == made.Feedback)
                    Logger.LogInformation(active.GradeFailure, "The finish has the rules' own words only.");
            }
            catch (OperationCanceledException) when (!leaving)
            {
                // It took too long: the rules' own words stand.
            }
            if (Gone())
                return;
            note = written ?? string.Empty;
            StateHasChanged();
            // Kept under the gate, where nothing else is saving.
            await RunAsync(null, current => current.KeepNoteAsync(made, written, CancellationToken.None));
        }
        catch (OperationCanceledException) when (leaving)
        {
            return;
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "{Mode} could not make its finish screen.", Mode);
            if (Gone())
                return;
            note ??= finish?.Feedback ?? string.Empty;
        }
        StateHasChanged();
    }

    /// <summary>The first step of today's plan still to do besides this one. Without the plan the way back to Study is enough.</summary>
    private async Task<DailyPlanItem?> ReadNextStepAsync()
    {
        if (Mode != DailyReviewMode.Session || !Owned)
            return null;
        try
        {
            var plan = await Plans.GetCachedPlanAsync(ct: lifetime.Token);
            var step = StudyBoardRules.Steps(plan).FirstOrDefault(step => step is { IsExtra: false, IsCompleted: false, Activity: not PlanActivityType.DailyReview });
            return Owned && step is not null ? plan!.Items.First(item => item.Id == step.Id) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogWarning(ex, "Daily Review could not read what today's plan holds next.");
            return null;
        }
    }
}
