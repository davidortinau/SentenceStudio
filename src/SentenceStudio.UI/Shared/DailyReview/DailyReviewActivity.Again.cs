using Microsoft.Extensions.Logging;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.WebUI.Shared.DailyReview;

// "You again": the places a word was met in, before its sentence is asked for.
public sealed partial class DailyReviewActivity
{
    private int? translatingPlace;
    private (string StepId, string Meaning)? translated;
    private Exception? againFailure;

    private bool ShowsPlaces => phase == Phase.Ready && !IsAtStart && runner?.Session is { ShowsPlaces: true };

    /// <summary>"Later": the word rests, and the session goes on.</summary>
    private Task LaterAsync(string stepId) => RunAsync(stepId, current => current.LaterAsync(CancellationToken.None));

    /// <summary>"Use it in a sentence": the places give way to the field, and the writing is timed from here.</summary>
    private Task UseInSentenceAsync(string stepId) => ApplyAsync(stepId, session =>
    {
        if (!session.UseInSentence())
            return false;
        onStep.Restart();
        return true;
    });

    /// <summary>What a place's sentence means, when it is asked for. One at a time; the rest of the page stays usable.</summary>
    private async Task TranslatePlaceAsync(string stepId, int place)
    {
        DailyReviewRunner active;
        DailyReviewStep step;
        await gate.WaitAsync();
        try
        {
            if (translatingPlace is not null || !CanAct(stepId) || !ShowsPlaces || Step is not { } current
                || place < 0 || place >= current.Places.Length || current.Places[place].Meaning is not null)
                return;
            (active, step, translatingPlace, noticeKey) = (runner!, current, place, null);
        }
        finally
        {
            gate.Release();
        }
        StateHasChanged();
        string? meaning = null;
        using (var limit = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token))
        {
            limit.CancelAfter(HelpLimit);
            try
            {
                meaning = await active.TranslatePlaceAsync(step, place, limit.Token).WaitAsync(limit.Token);
            }
            catch (OperationCanceledException)
            {
                // Left, or it took too long.
            }
        }
        translatingPlace = null;
        // Too late for a step that is no longer on screen.
        if (leaving || Step?.Id != stepId)
            return;
        if (meaning is not null)
        {
            translated = (stepId, meaning);
            await RunAsync(stepId, current => current.ApplyAsync(session => session.SetPlaceMeaning(stepId, place, meaning), CancellationToken.None));
            return;
        }
        Logger.LogWarning(active.GradeFailure, "A sentence of \"You again\" could not be translated.");
        if (ShowsPlaces)
            noticeKey = "DailyReview_TranslateFailed";
    }

    private void LogAgainFailure()
    {
        if (runner?.AgainFailure is { } failure && !ReferenceEquals(failure, againFailure))
            Logger.LogWarning(againFailure = failure, "\"You again\" could not look through the learner's texts.");
    }
}
