using AndroidX.Compose;
using AndroidX.Compose.UI.Text.Input;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Daily Review, its quick pass and Conjugation: the presenter, the field's text and the commands. What
/// is drawn is in AndroidSliceShell.DailyReview.Compose.cs and the files beside it. The words, answers
/// and recording are the presenter's, so a fold or a rotation loses nothing.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private static readonly DailyReviewText DailyReviewWords = new(Localize);

    private NativeDailyReviewPresenter? _dailyReview;
    private bool _dailyReviewSwapping;

    /// <summary>Which answer the field holds: the step, and whether the right answer is being retyped. Null without a field.</summary>
    private string? _dailyReviewField;

    internal NativeDailyReviewState DailyReview { get; private set; } = new(NativePhase.Loading);

    /// <summary>
    /// The text of the field on screen. Each field has its own: a keyboard ends an open Korean syllable
    /// after the answer is sent, and that must land in the field it was typed in, not in the next one.
    /// </summary>
    internal MutableState<TextFieldValue> DailyReviewDraft { get; private set; } =
        new(ComposeExtensions.NewTextFieldValue(string.Empty));

    private async Task OpenDailyReviewAsync(NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        if (ActivityServices is not { } services)
            return;
        var presenter = services.GetRequiredService<NativeDailyReviewPresenter>();
        presenter.Text = DailyReviewWords;
        presenter.LanguageName = LanguageName;
        presenter.StateChanged += OnDailyReviewChanged;
        _dailyReview = presenter;
        Publish(() => DailyReview = new(NativePhase.Loading));
        await presenter.OpenAsync(launch, cancellationToken);
        PublishDailyReview(presenter);
    }

    private async Task ExitDailyReviewAsync(CancellationToken cancellationToken)
    {
        if (_dailyReview is not { } presenter)
            return;
        SyncDailyReviewDraft();
        await presenter.ExitAsync(cancellationToken);
    }

    private void ReleaseDailyReview()
    {
        if (_dailyReview is { } presenter)
        {
            presenter.StateChanged -= OnDailyReviewChanged;
            presenter.Dispose();
        }
        _dailyReview = null;
        _dailyReviewSwapping = false;
        _dailyReviewField = null;
        DailyReviewDraft = new(ComposeExtensions.NewTextFieldValue(string.Empty));
    }

    /// <summary>The app left the screen: sound and recording stop, and what is typed is saved.</summary>
    private void SuspendDailyReview() =>
        DailyReviewCommand((presenter, token) => presenter.SuspendAsync(token));

    private void OnDailyReviewChanged(NativeDailyReviewState state)
    {
        if (_dailyReview is { } presenter)
            PublishDailyReview(presenter);
    }

    // The latest state, not the one handed over: a phrase or a grade can publish in between.
    private void PublishDailyReview(NativeDailyReviewPresenter presenter) => Publish(() =>
    {
        if (!ReferenceEquals(_dailyReview, presenter))
            return;
        var state = DailyReview = presenter.State;
        _dailyReviewSwapping &= state.CanSwap;
        // The field takes the saved draft only when it is another field; a publish while typing never touches it.
        var field = state.Types ? $"{state.Step!.Id}:{state.Answer.MustRetype}" : null;
        if (field == _dailyReviewField)
            return;
        _dailyReviewField = field;
        DailyReviewDraft = new(DailyReviewTyped(field is null ? string.Empty : state.Answer.Draft));
    });

    /// <summary>Hands the field's text to the presenter. True when a message about the last text has to go.</summary>
    private bool SyncDailyReviewDraft()
    {
        if (_dailyReview is not { } presenter || !DailyReview.Types
            || presenter.State is not { Types: true } state || state.Step?.Id != DailyReview.Step?.Id
            || state.Answer.MustRetype != DailyReview.Answer.MustRetype)
            return false;
        var typed = DailyReviewDraft.Value.Text ?? string.Empty;
        if (string.Equals(typed, state.Answer.Draft, StringComparison.Ordinal))
            return false;
        presenter.SetDraft(typed);
        return state.NotInThere;
    }

    /// <summary>Commands bypass the shell's busy gate, so Back stays available while a sentence is graded; the presenter serializes them.</summary>
    private void DailyReviewCommand(
        Func<NativeDailyReviewPresenter, CancellationToken, Task<NativeDailyReviewState>> command)
    {
        if (_dailyReview is not { } presenter)
            return;
        SyncDailyReviewDraft();
        _ = RunDailyReviewAsync(presenter, command);
    }

    private async Task RunDailyReviewAsync(NativeDailyReviewPresenter presenter,
        Func<NativeDailyReviewPresenter, CancellationToken, Task<NativeDailyReviewState>> command)
    {
        try
        {
            await command(presenter, _lifetime.Token);
            PublishDailyReview(presenter);
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            ShowFailure(ex);
        }
    }

    /// <summary>
    /// What the keyboard did to <paramref name="draft"/>. A sentence wraps, and in a field that wraps
    /// a hardware Return types a line break: it sends the answer, as elsewhere.
    /// </summary>
    private void TypeDailyReview(MutableState<TextFieldValue> draft, TextFieldValue value)
    {
        var text = value.Text ?? string.Empty;
        if (!text.Contains('\n'))
        {
            draft.Value = value;
            return;
        }
        var before = draft.Value.Text ?? string.Empty;
        if (text.Length == before.Length + 1 && text.Replace("\n", string.Empty, StringComparison.Ordinal) == before)
            CheckDailyReview();
        else
            draft.Value = DailyReviewTyped(text.ReplaceLineEndings(" ").TrimEnd());
    }

    /// <summary>Text that is typed on: the cursor stands after it.</summary>
    private static TextFieldValue DailyReviewTyped(string text) => ComposeExtensions.NewTextFieldValue(text, text.Length);

    private void CheckDailyReview()
    {
        if (!string.IsNullOrWhiteSpace(DailyReviewDraft.Value.Text))
            DailyReviewCommand((presenter, token) => presenter.CheckAsync(token));
    }
}
