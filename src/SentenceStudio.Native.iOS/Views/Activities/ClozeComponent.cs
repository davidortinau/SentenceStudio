using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The Cloze page (source ClozeScreen): the blanked sentence and its translation over the docked
// answer bar (choices or the typed answer, the mode toggle, Go and the previous / next row).
internal sealed class ClozeComponent : Component, IActivityPage, IActivityPractice
{
    private const string KoreanSpeech = "ko-KR";
    private readonly ActivityHost _host;
    private readonly NativeClozePresenter _presenter;
    private NativeClozeState _state = new(NativePhase.Loading);
    private long _toastClosedId;
    private bool _inputFocused;

    internal ClozeComponent(ActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeClozePresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeClozeText.Title;

    Component IActivityPage.Component => this;

    public bool HasPracticed => _state.SessionTotal > 0;

    public bool IsRoundOver => _state.Phase == NativePhase.Summary;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeClozeState state)
    {
        _state = state;
        _host.Publish();
    }

    // Answers and navigation do not take the controller's busy gate: the presenter serializes
    // them and the 1.2 s advance must not disable Back (source ClozeScreen.Fire).
    private void Fire(Func<CancellationToken, Task<NativeClozeState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeClozeState>> action)
    {
        try
        {
            _state = await action(_host.Lifetime);
        }
        catch (OperationCanceledException) when (_host.Lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _host.Logger?.LogError(ex, "Next Cloze action failed.");
            _state = _state with { ErrorKey = NativeText.UnexpectedError };
        }
        _host.Publish();
    }

    /// <summary>Source InputBar: 2 choice columns up to 768 pt wide, 5 above.</summary>
    internal static int ChoiceColumns(double viewportWidth) => viewportWidth <= 768 ? 2 : 5;

    // The field reports its focus; a change draws the page again, so a later clear reaches the field.
    private void ChangeFocus(bool focused)
    {
        if (_inputFocused == focused)
            return;
        _inputFocused = focused;
        _host.Publish();
    }

    private void ClearFocus() => ChangeFocus(false);

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var items = new List<Element>();
        var centered = false;
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                centered = true;
                items.AddRange(ActivityParts.Loading(NativeClozeAccess.Loading, Text(NativeClozeText.Loading),
                    style));
                break;
            case NativePhase.Summary:
                items.Add(Summary(state, style));
                break;
            case NativePhase.Ready:
                items.AddRange(Sentence(state, style));
                break;
            default:
                // Empty, Error and Blocked offer only Go Back (source empty state).
                var empty = state.Phase == NativePhase.Empty;
                items.AddRange(ActivityParts.EmptyOrError(empty,
                    empty ? NativeClozeAccess.Empty : NativeClozeAccess.Error,
                    Text(state.ErrorKey ?? NativeClozeText.NoSentences), NativeClozeAccess.EmptyBack, _host.Exit,
                    style));
                break;
        }
        var scroll = ActivityParts.Page(NativeClozeAccess.Screen, "native.cloze.content",
            Text(NativeClozeText.Title), items, style, centered, clearFocus: ClearFocus);
        // Source: the activity-input-bar sits outside activity-content, docked at the bottom.
        // The root stays the same BottomInset on every path; only Ready adds the bar.
        var inset = new AppBottomInset("native.cloze.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = state.Phase == NativePhase.Ready ? [scroll, InputBar(state, style)] : [scroll],
        };
        var toast = NativeMessages.LatestToast(state.Notice) is { } latest && latest.Id > _toastClosedId
            ? latest : null;
        return style.MessageToast("native.cloze.toast", toast, id =>
        {
            if (id <= _toastClosedId)
                return;
            _toastClosedId = id;
            _host.Publish();
        }, inset);
    }

    private IEnumerable<Element> Sentence(NativeClozeState state, AppStyle style)
    {
        // VoiceOver reads the blank as a word, never as underscores or the answer.
        var spoken = state.DisplaySentence.Replace(NativeClozeChallenge.BlankMarker,
            Text(NativeClozeText.Blank), StringComparison.Ordinal);
        yield return style.Text(NativeClozeAccess.Sentence, state.DisplaySentence, TextRole.Display,
            speechLanguage: KoreanSpeech, accessibilityText: spoken);
        if (state.Translation.Length > 0)
            yield return style.Text(NativeClozeAccess.Translation, state.Translation, TextRole.Body2,
                AppTextTone.Secondary);
        if (state.IsGraded)
        {
            var correct = state.LastWasCorrect == true;
            var message = correct
                ? Text(NativeClozeText.Correct)
                : string.Format(CultureInfo.CurrentCulture, Text(NativeClozeText.AnswerWas), state.CorrectAnswer);
            yield return style.Alert(NativeClozeAccess.Feedback, message,
                correct ? NativeMessageKind.Success : NativeMessageKind.Error, compact: true);
        }
        // The probe outcome is a success/info toast, never inline.
        if (ActivityParts.Banners("native.message.banner", NativeClozeAccess.Notice,
                NativeMessages.Banners(state.Notice), style) is { } banner)
            yield return banner;
        if (state.ErrorKey is { } error)
            yield return style.InlineMessage(NativeClozeAccess.Error, Text(error), NativeMessageKind.Error, Text,
                compact: true);
    }

    private Surface InputBar(NativeClozeState state, AppStyle style)
    {
        var rows = new List<Element>();
        var choices = state.InputMode == NativeClozeInputMode.MultipleChoice;
        if (choices && !state.Options.IsDefaultOrEmpty)
            rows.Add(new VGrid("native.cloze.choices")
            {
                Columns = ChoiceColumns(style.ViewportWidth),
                Spacing = 8,
                RowSpacing = 8,
                Children = [.. state.Options.Select((option, index) => Choice(state, style, option, index))],
            });

        var actions = new List<Element>();
        if (!choices)
        {
            // Source OnSubmit(SubmitAsync): Return checks the answer.
            var field = ActivityParts.Field(NativeClozeAccess.Answer, Text(NativeClozeText.TypeMissingWord),
                state.TypedAnswer, value =>
                {
                    // Store only, no publish (keeps a Hangul composition); the page's state takes the
                    // text too, or the next redraw (a focus change) puts the old answer back.
                    _presenter.SetTypedAnswer(value);
                    _state = _presenter.State;
                }, Submit, !state.IsGraded, _inputFocused, ChangeFocus);
            actions.Add(style.InputBox("native.cloze.answer.box", field));
        }
        actions.Add(style.Button(NativeClozeAccess.ModeToggle,
            Text(choices ? NativeClozeText.Type : NativeClozeText.Choices),
            () => Fire(_presenter.ToggleModeAsync), AppButtonRole.Secondary));
        actions.Add(style.Button(NativeClozeAccess.Submit, Text(NativeClozeText.Go), Submit,
            enabled: !state.IsGraded, customAvailability: true));
        rows.Add(new Surface("native.cloze.actions")
        {
            Axis = "horizontal",
            Spacing = 8,
            FlexibleWidth = true,
            // Source HStack.WithFlexibleWidth keeps its content at the leading edge.
            FrameAlignment = "leading",
            Alignment = "center",
            Children = [.. actions],
        });
        rows.Add(ActivityParts.Navigator("native.cloze.navigator", NativeClozeAccess.Previous,
            NativeClozeAccess.Position, NativeClozeAccess.Next, state.Index, state.Total, state.CanGoPrevious,
            true, () => Fire(_presenter.PreviousAsync), () => Fire(_presenter.NextAsync), style, bordered: true));
        // Source DockedBar on the body background.
        return ActivityParts.DockedBar(NativeClozeAccess.InputBar, [.. rows], style);
    }

    private void Submit()
    {
        _inputFocused = false;
        Fire(_presenter.SubmitAsync);
    }

    private ActionButton Choice(NativeClozeState state, AppStyle style, string option, int index)
    {
        var appearance = style.Appearance;
        var correct = state.IsGraded && option == state.CorrectAnswer;
        var wrong = state.IsGraded && !correct && option == state.SelectedOption;
        var fill = correct ? appearance.Success : wrong ? appearance.Danger : appearance.BodyBackground;
        var border = correct ? appearance.Success : wrong ? appearance.Danger
            : option == state.SelectedOption ? appearance.Primary : appearance.BootstrapButtonBorder;
        var ink = correct || wrong ? new ColorPair("#FFFFFF", "#FFFFFF") : appearance.Text;
        var id = $"{NativeClozeAccess.Choice}.{index}";
        return new ActionButton(id)
        {
            Style = "bootstrap",
            // Source IsEnabled = !IsGraded. The Next Button default DisabledOpacity is 1.0; the
            // reference build draws graded choices at half opacity (measured on the fills).
            IsEnabled = !state.IsGraded,
            DisabledOpacity = 0.5,
            FlexibleWidth = true,
            FrameAlignment = "center",
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            PaddingTop = 8,
            PaddingBottom = 8,
            PaddingLeading = 12,
            PaddingTrailing = 12,
            CornerRadius = appearance.BootstrapRadius,
            FillLight = fill.Light,
            FillDark = fill.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = 1,
            AccessibilityText = option,
            AccessibilitySelected = option == state.SelectedOption,
            Action = () => Fire(token => _presenter.ChooseAsync(option, token)),
            Children = [style.Text(id + ".text", option, TextRole.Body1, color: ink,
                speechLanguage: KoreanSpeech)],
        };
    }

    private Surface Summary(NativeClozeState state, AppStyle style)
    {
        var appearance = style.Appearance;
        // Source style.Card(stats, maxWidth: 340) (Features/Activities/ClozeScreen.cs:253).
        var card = ActivityParts.StatsCard("native.cloze.summary.card",
        [
            ActivityParts.Stat(NativeClozeAccess.SummaryCorrect,
                state.SessionCorrect.ToString(CultureInfo.CurrentCulture), Text(NativeClozeText.CorrectCount),
                appearance.Success, style, 0),
            ActivityParts.Stat(NativeClozeAccess.SummaryIncorrect,
                state.SessionIncorrect.ToString(CultureInfo.CurrentCulture), Text(NativeClozeText.IncorrectCount),
                appearance.Danger, style, 0),
            ActivityParts.Stat(NativeClozeAccess.SummaryAccuracy,
                string.Format(CultureInfo.CurrentCulture, "{0}%", state.AccuracyPercent),
                Text(NativeClozeText.Accuracy), appearance.Primary, style, 0),
        ], 32, LayoutMetrics.CardInset, 340);
        return new Surface(NativeClozeAccess.Summary)
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            Alignment = "center",
            FrameAlignment = "center",
            Children =
            [
                ActivityParts.Heading("native.cloze.summary.title", "checklist",
                    Text(NativeClozeText.SessionComplete), style),
                card,
                AppStyle.CenteredRow("native.cloze.continue.frame",
                    style.Button(NativeClozeAccess.ContinuePractice, Text(NativeClozeText.ContinuePractice),
                        () => Fire(_presenter.ContinuePracticeAsync))),
                AppStyle.CenteredRow("native.cloze.done.frame",
                    style.Button(NativeClozeAccess.Done, Text(NativeClozeText.Done), _host.Exit,
                        AppButtonRole.Secondary)),
            ],
        };
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
