using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Services.DailyReview;
using SentenceStudio.Shared.Reading;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// Daily Review, its quick pass and Conjugation. Every step is two groups, what is asked (the
/// subject) and what is done about it (the action, with its buttons at the bottom); only where they
/// go changes with the window. The words, answers and recording are the presenter's, so a fold or a
/// rotation loses nothing.
/// </summary>
internal sealed partial class DailyReviewComponent : Component, IActivityPage, IActivitySuspends
{
    private const double SideBySideMinWidth = 700;
    private const double SideBySidePhoneMinHeight = 500;
    private const double ColumnMaxWidth = 560;
    private const double DesktopColumnMaxWidth = 640;
    private const double TabletMaxWidth = 960;
    /// <summary>From this text size a half no longer holds a whole word of the prompt.</summary>
    private const double SideBySideMaxTextScale = 1.6;

    private readonly ActivityHost _host;
    private readonly NativeDailyReviewPresenter _presenter;
    private readonly DailyReviewText _text = new(AppController.Text);
    private readonly Announcer _announcer = new();
    private NativeDailyReviewState _state = new(NativePhase.Loading);
    private bool _swapping;
    private bool _focused;
    private string? _focusedFor;

    internal DailyReviewComponent(ActivityHost host, bool conjugation)
    {
        _host = host;
        TitleKey = conjugation ? "Activity_Conjugation" : "Activity_DailyReview";
        _presenter = host.Services.GetRequiredService<NativeDailyReviewPresenter>();
        _presenter.StateChanged += OnStateChanged;
        _presenter.Text = _text;
        _presenter.LanguageName = AppController.LanguageName;
    }

    public string TitleKey { get; }

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    public void Suspend() => Fire(_presenter.SuspendAsync);

    private void OnStateChanged(NativeDailyReviewState state)
    {
        _state = state;
        _swapping &= state.CanSwap;
        // The field takes the keyboard once when it appears, and again when the answer has to be typed.
        var focusFor = state.Types ? $"{state.Step!.Id}:{state.Answer.MustRetype}" : null;
        if (focusFor != _focusedFor)
        {
            _focusedFor = focusFor;
            _focused = focusFor is not null;
        }
        _host.Publish();
    }

    // Commands do not take the controller's busy gate: grading can take seconds and must not disable Back.
    private void Fire(Func<CancellationToken, Task<NativeDailyReviewState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeDailyReviewState>> action)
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
            _host.Logger?.LogError(ex, "Daily Review action failed.");
            _state = _state with { Notice = NativeMessage.Error(NativeText.UnexpectedError) };
        }
        _host.Publish();
    }

    private string Speech => ReadingText.PassageLanguageTag(_state.Language, null) ?? string.Empty;
    private string LanguageName => AppController.LanguageName(_state.Language);

    // ---- Layout -------------------------------------------------------------------------------

    // A component's root has to stay the same element while the layout inside it changes with a fold.
    protected override Element Body() => new VStack(NativeDailyReviewAccess.Screen) { Spacing = 0, Children = [Layout(_state, _host.Style())] };

    private Element Layout(NativeDailyReviewState state, AppStyle style)
    {
        if (state is { Phase: NativePhase.Ready, Review: { } review })
        {
            if (state.Start is { } start)
                return StartLayout(state, start, style);
            if (review.Finished)
                return FinishLayout(state, style);
            return _swapping ? ShownLayout(state, state.Step!, style) : state.Step!.Kind switch
            {
                DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence => TypedLayout(state, state.Step, style),
                DailyReviewStepKind.Offer => OfferLayout(state, state.Step, style),
                _ => ShownLayout(state, state.Step, style),
            };
        }
        var (items, buttons) = Content(state, style);
        return Pane(NativeDailyReviewAccess.Subject, items, buttons, style, OneColumnMaxWidth);
    }

    /// <summary>What went wrong with saving or sound, over whatever is on screen.</summary>
    private List<Element> Notices(NativeDailyReviewState state, AppStyle style)
    {
        var notices = new List<Element>();
        if (state.SaveFailed)
            notices.Add(style.Alert(NativeDailyReviewAccess.Notice + ".save", _text["DailyReview_SaveFailed"], NativeMessageKind.Warning, compact: true));
        if (state.Notice is { } notice)
            notices.Add(style.InlineMessage(NativeDailyReviewAccess.Notice, notice.Format(AppController.Text), notice.Kind, AppController.Text, compact: true));
        return notices;
    }

    private static double OneColumnMaxWidth => OperatingSystem.IsMacOS() ? DesktopColumnMaxWidth : ColumnMaxWidth;

    // A partly folded phone comes first: held upright it is narrower than two columns need.
    private bool TwoPanes(AppStyle style) => _host.HingePartlyOpen()
        || !OperatingSystem.IsMacOS() && style.TextScale <= SideBySideMaxTextScale && style.ViewportWidth >= SideBySideMinWidth
        && (!NativeDeviceIdiom.IsPhone || style.ViewportHeight >= SideBySidePhoneMinHeight);

    /// <summary>The two groups beside each other, or on both sides of a fold, where they are always halves. A coloured one goes to the edge of a wide screen.</summary>
    private Element Panes(Element subject, Element action, double subjectShare, double maxWidth = TabletMaxWidth) => NativeDeviceIdiom.IsPhone || _host.HingePartlyOpen()
        ? new ArrangementView(NativeDailyReviewAccess.Screen + ".halves")
        {
            Style = "split",
            Children = [subject.SplitArrangementLayoutRatio(_host.HingePartlyOpen() ? 0.5 : subjectShare), action],
        }.Background(AppColors.Page.ToColor())
        : new HStack(NativeDailyReviewAccess.Screen + ".columns")
        {
            Alignment = VerticalAlignment.Top,
            Spacing = 0,
            Children = [subject, action],
        }.Frame(maxWidth: maxWidth).Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
            .Background(AppColors.Page.ToColor());

    // One scrolling group with its buttons over the bottom, above the keyboard when it is up.
    private Element Pane(string key, IEnumerable<Element> items, Element[] buttons, AppStyle style, double maxWidth = 0)
    {
        Element pane = new Scroll(key)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            Title = string.Empty,
            Padding = 0,
            ScrollDismissesKeyboard = "interactively",
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [Column(key + ".content", [.. items], maxWidth, 8, LayoutMetrics.PageGap)],
        };
        return buttons.Length == 0 ? pane
            : pane.SafeAreaInset(VerticalEdge.Bottom, 0, [Column(key + ".buttons", buttons, maxWidth, 8, LayoutMetrics.ItemGap, AppColors.Page)]);
    }

    private static Surface Column(string key, Element[] items, double maxWidth, double vertical, double spacing, ColorPair? fill = null) => new(key)
    {
        Spacing = spacing,
        FlexibleWidth = true,
        MaxWidth = maxWidth,
        FrameAlignment = maxWidth > 0 ? "center" : "leading",
        PaddingTop = vertical,
        PaddingBottom = vertical,
        PaddingLeading = 16,
        PaddingTrailing = 16,
        FillLight = fill?.Light ?? string.Empty,
        FillDark = fill?.Dark ?? string.Empty,
        Children = items,
    };

    // ---- Content ------------------------------------------------------------------------------

    /// <summary>Loading, nothing to review, and what cannot be opened.</summary>
    private (List<Element> Items, Element[] Buttons) Content(NativeDailyReviewState state, AppStyle style)
    {
        var conjugation = state.Mode == DailyReviewMode.Conjugation;
        return state.Phase switch
        {
            NativePhase.Idle or NativePhase.Loading => ([.. ActivityParts.Loading(NativeDailyReviewAccess.Loading, AppController.Text("Common_Loading"), style)], []),
            NativePhase.Empty => (
            [
                Title(state, style),
                style.Text(NativeDailyReviewAccess.Empty, _text[conjugation ? "Conjugation_EmptyTitle" : "DailyReview_EmptyTitle"], TextRole.Title2, heading: true),
                style.Text(NativeDailyReviewAccess.Empty + ".why", _text[conjugation ? "Conjugation_EmptyBody" : "DailyReview_EmptyBody"], TextRole.Body1, AppTextTone.Secondary),
            ], [BackToStudy(style)]),
            _ => ([style.InlineMessage(NativeDailyReviewAccess.Error, AppController.Text(state.ErrorKey ?? NativeText.UnexpectedError), NativeMessageKind.Error, AppController.Text)],
                state.Phase == NativePhase.Error
                    ? [Primary(NativeDailyReviewAccess.Next, AppController.Text(NativeText.Retry), () => Fire(_presenter.RetryAsync), style), BackToStudy(style, AppButtonRole.Secondary)]
                    : [BackToStudy(style)]),
        };
    }

    private StyledText Title(NativeDailyReviewState state, AppStyle style) =>
        style.Text(NativeDailyReviewAccess.Title, AppController.Text(TitleKey), TextRole.Title1, heading: true);

    private Element BackToStudy(AppStyle style, AppButtonRole role = AppButtonRole.Primary) =>
        style.Button(NativeDailyReviewAccess.Done, _text["DailyReview_BackToStudy"], _host.Exit, role, fullWidth: true);

    // The announcement is what the last answer was: VoiceOver reads it once, when it changes.
    private Element Primary(string key, string title, Action action, AppStyle style, bool enabled = true, string announcement = "") =>
        style.Button(key, title, action, enabled: enabled, fullWidth: true, customAvailability: true,
            announcement: announcement, announcementRequest: _announcer.Request(announcement));

    // One bar for each stage, each with its share done; its words are the line under it.
    private Element Progress(NativeDailyReviewState state, AppStyle style, bool bare)
    {
        if (state.Progress is not { } progress)
            return new Surface(NativeDailyReviewAccess.Progress);
        var line = _text.Progress(progress);
        return new Surface(NativeDailyReviewAccess.Progress)
        {
            Spacing = 4,
            FlexibleWidth = true,
            AccessibilityText = line,
            Children =
            [
                new Surface(NativeDailyReviewAccess.Progress + ".bars")
                {
                    Axis = "horizontal",
                    Spacing = 6,
                    FlexibleWidth = true,
                    Children = [.. progress.Stages.Select((stage, index) => (Element)AppStyle.Bar($"{NativeDailyReviewAccess.Progress}.{index}",
                        stage.Fraction, 1, 5, completion: false, _text.Stage(stage.Stage)))],
                },
                .. bare ? [] : new Element[] { style.Text(NativeDailyReviewAccess.Progress + ".line", line, TextRole.Small, AppTextTone.Secondary) },
            ],
        };
    }

    private static ActionButton Circle(string id, string symbol, string label, Action action, AppStyle style, bool enabled = true, double prominent = 0)
    {
        var fill = prominent > 0 ? AppColors.Primary : AppColors.Elevated;
        var ink = prominent > 0 ? AppColors.OnPrimary : AppColors.Text;
        return new(id)
        {
            Style = "plain",
            AccessibilityText = label,
            IsEnabled = enabled,
            DisabledOpacity = 0.45,
            Action = action,
            Children =
            [
                new AppCircle(id + ".circle")
                {
                    Diameter = prominent > 0 ? prominent : LayoutMetrics.MinimumTouchHeight,
                    FillLight = fill.Light,
                    FillDark = fill.Dark,
                    BorderLight = AppColors.Border.Light,
                    BorderDark = AppColors.Border.Dark,
                    BorderWidth = prominent > 0 ? 0 : 1,
                    Children = [new AppSymbol(id + ".symbol") { Name = symbol, ColorLight = ink.Light, ColorDark = ink.Dark, Size = prominent > 0 ? prominent * 0.4 : 16, AccessibilityHidden = true }],
                },
            ],
        };
    }

    private static Element Panel(string title, string body, NativeMessageKind kind, AppStyle style)
    {
        List<Element> rows = [style.Text(NativeDailyReviewAccess.Feedback + ".title", title, TextRole.Body1Strong, color: style.AlertColors(kind).Text)];
        if (body.Length > 0)
            rows.Add(style.Text(NativeDailyReviewAccess.Feedback + ".body", body, TextRole.Body2));
        return style.AlertPanel(NativeDailyReviewAccess.Feedback, [.. rows], kind, compact: true);
    }

    private void Check()
    {
        if (!string.IsNullOrWhiteSpace(_state.Answer.Draft))
            Fire(_presenter.CheckAsync);
    }

    private Element[] Buttons(NativeDailyReviewState state, DailyReviewStep step, DailyReviewFeedback? feedback, AppStyle style)
    {
        var announcement = state.NotInThere ? _text.Format("DailyReview_NotInThere", step.Word)
            : SpokenComparison(step, state.Answer) is { } compared ? compared
            : feedback is null ? string.Empty : $"{feedback.Title}. {feedback.Body} {feedback.Example}";
        Element Next(string key, bool enabled = true) => Primary(NativeDailyReviewAccess.Next, _text[key], () => Fire(_presenter.NextAsync), style, enabled, announcement);
        Element Secondary(string key, string id, Action action) => style.Button(id, _text[key], action, AppButtonRole.Secondary, !state.IsGrading, fullWidth: true);
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged:
                return [Next("DailyReview_Next")];
            // Skip is always there, and goes on as Next does: nothing here is judged.
            case DailyReviewStepKind.Say:
                return state.HasRecording || state.IsRecording
                    ? [Pair(style, Secondary("DailyReview_Skip", NativeDailyReviewAccess.Next + ".skip", () => Fire(_presenter.NextAsync)), Next("DailyReview_Next", !state.IsRecording))]
                    : [Secondary("DailyReview_Skip", NativeDailyReviewAccess.Next, () => Fire(_presenter.NextAsync))];
        }
        if (state.IsAnswered)
        {
            // Retyping the right answer: Check takes it, and Continue follows.
            var forward = state.Answer.MustRetype
                ? Primary(NativeDailyReviewAccess.Check, _text["DailyReview_Check"], Check, style, !string.IsNullOrWhiteSpace(state.Answer.Draft), announcement)
                : Next("DailyReview_Continue", state.CanGoOn);
            return state.CanOverride
                ? [Pair(style, Secondary("VocabQuiz_IWasCorrect", NativeDailyReviewAccess.Override, () => Fire(_presenter.OverrideAsync)), forward)] : [forward];
        }
        var dontKnow = Secondary("DailyReview_DontKnow", NativeDailyReviewAccess.DontKnow, () => Fire(_presenter.DontKnowAsync));
        if (!state.Types && step.Kind != DailyReviewStepKind.SpotForms)
            return state.CanSwap ? [Pair(style, Secondary("DailyReview_DifferentWord", NativeDailyReviewAccess.Different, () => Swapping(true)), dontKnow)] : [dontKnow];
        var ready = step.Kind == DailyReviewStepKind.SpotForms ? !state.Answer.Chosen.IsEmpty : !string.IsNullOrWhiteSpace(state.Answer.Draft);
        Element check = state.IsGrading ? ActivityParts.BusyButton(NativeDailyReviewAccess.Check, _text["DailyReview_Grading"], style)
            : Primary(NativeDailyReviewAccess.Check, _text["DailyReview_Check"], Check, style, ready, announcement);
        if (step.Kind == DailyReviewStepKind.SpotForms)
            check = Primary(NativeDailyReviewAccess.Check, _text["DailyReview_Check"], () => Fire(_presenter.CheckAsync), style, ready);
        // With too few words to choose from, the new word's first question is a typed one.
        return state.CanSwap ? [Pair(style, dontKnow, check), Secondary("DailyReview_DifferentWord", NativeDailyReviewAccess.Different, () => Swapping(true))]
            : [Pair(style, dontKnow, check)];
    }

    // Two buttons side by side, or one above the other when the text is too large for that.
    private static Element Pair(AppStyle style, Element first, Element second) => new Surface(NativeDailyReviewAccess.Action + ".pair")
    {
        Axis = style.TextScale > SideBySideMaxTextScale ? "vertical" : "horizontal",
        Spacing = LayoutMetrics.ItemGap,
        FlexibleWidth = true,
        Children = [first, second],
    };

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
