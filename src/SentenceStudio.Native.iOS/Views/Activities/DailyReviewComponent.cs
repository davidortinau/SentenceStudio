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
    private readonly ActivityHost _host;
    private readonly NativeDailyReviewPresenter _presenter;
    private readonly DailyReviewText _text = new(AppController.Text);
    private readonly Announcer _announcer = new();
    private readonly ActivityScreen _screen;
    private readonly TypingLine _line;
    private NativeDailyReviewState _state = new(NativePhase.Loading);
    private bool _swapping;

    internal DailyReviewComponent(ActivityHost host, bool conjugation)
    {
        _host = host;
        _screen = new(host, new(NativeDailyReviewAccess.Screen, NativeDailyReviewAccess.Subject, NativeDailyReviewAccess.Action, NativeDailyReviewAccess.Title));
        _line = new(host, NativeDailyReviewAccess.Input, () => _state.Answer.Draft, Typed, Check);
        TitleKey = conjugation ? "Activity_Conjugation" : "Activity_DailyReview";
        _presenter = host.Services.GetRequiredService<NativeDailyReviewPresenter>();
        _presenter.StateChanged += OnStateChanged;
        _presenter.Text = _text;
        _presenter.LanguageName = AppController.LanguageName;
    }

    public string TitleKey { get; }

    public bool IsEmpty => _state.Phase == NativePhase.Empty;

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
        // The keyboard comes with the field, and again when the answer has to be typed.
        _line.FocusFor(state.Types ? $"{state.Step!.Id}:{state.Answer.MustRetype}" : null);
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

    protected override Element Body() => _screen.Root(Layout(_state, _host.Style()));

    private AnswerParts Parts(AppStyle style) => new(_text, Speech, style);

    private Element Layout(NativeDailyReviewState state, AppStyle style)
    {
        if (state is { Phase: NativePhase.Ready, Review: { } review })
        {
            if (state.Start is { } start)
                return StartLayout(state, start, style);
            if (review.Finished)
                return FinishLayout(state, style);
            if (state.ShowsPlaces)
                return AgainLayout(state, state.Step!, style);
            return _swapping ? ShownLayout(state, state.Step!, style) : state.Step!.Kind switch
            {
                DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence => TypedLayout(state, state.Step, style),
                DailyReviewStepKind.Offer => OfferLayout(state, state.Step, style),
                _ => ShownLayout(state, state.Step, style),
            };
        }
        if (state.Phase is NativePhase.Idle or NativePhase.Loading)
            return _screen.WaitingChapter(NativeDailyReviewAccess.Loading, AppController.Text(TitleKey), AppController.Text("Common_Loading"), null, style);
        var (items, buttons) = Content(state, style);
        return _screen.Plain(items, buttons);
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

    // ---- Content ------------------------------------------------------------------------------

    /// <summary>Nothing to review, and what cannot be opened.</summary>
    private (List<Element> Items, Element[] Buttons) Content(NativeDailyReviewState state, AppStyle style)
    {
        var empty = _text.Empty(state.Mode == DailyReviewMode.Conjugation, state.Language);
        return state.Phase switch
        {
            NativePhase.Empty => (
            [
                Title(state, style),
                style.Text(NativeDailyReviewAccess.Empty, empty.Title, TextRole.Title2, heading: true),
                style.Text(NativeDailyReviewAccess.Empty + ".why", empty.Body, TextRole.Body1, AppTextTone.Secondary),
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
                    ? [_screen.Pair(style, Secondary("DailyReview_Skip", NativeDailyReviewAccess.Next + ".skip", () => Fire(_presenter.NextAsync)), Next("DailyReview_Next", !state.IsRecording))]
                    : [Secondary("DailyReview_Skip", NativeDailyReviewAccess.Next, () => Fire(_presenter.NextAsync))];
        }
        if (state.IsAnswered)
        {
            // Retyping the right answer: Check takes it, and Continue follows.
            var forward = state.Answer.MustRetype
                ? Primary(NativeDailyReviewAccess.Check, _text["DailyReview_Check"], Check, style, !string.IsNullOrWhiteSpace(state.Answer.Draft), announcement)
                : Next("DailyReview_Continue", state.CanGoOn);
            return state.CanOverride
                ? [_screen.Pair(style, Secondary("VocabQuiz_IWasCorrect", NativeDailyReviewAccess.Override, () => Fire(_presenter.OverrideAsync)), forward)] : [forward];
        }
        var dontKnow = Secondary("DailyReview_DontKnow", NativeDailyReviewAccess.DontKnow, () => Fire(_presenter.DontKnowAsync));
        if (!state.Types && step.Kind != DailyReviewStepKind.SpotForms)
            return state.CanSwap ? [_screen.Pair(style, Secondary("DailyReview_DifferentWord", NativeDailyReviewAccess.Different, () => Swapping(true)), dontKnow)] : [dontKnow];
        var ready = step.Kind == DailyReviewStepKind.SpotForms ? !state.Answer.Chosen.IsEmpty : !string.IsNullOrWhiteSpace(state.Answer.Draft);
        Element check = state.IsGrading ? ActivityParts.BusyButton(NativeDailyReviewAccess.Check, _text["DailyReview_Grading"], style)
            : Primary(NativeDailyReviewAccess.Check, _text["DailyReview_Check"], Check, style, ready, announcement);
        if (step.Kind == DailyReviewStepKind.SpotForms)
            check = Primary(NativeDailyReviewAccess.Check, _text["DailyReview_Check"], () => Fire(_presenter.CheckAsync), style, ready);
        // With too few words to choose from, the new word's first question is a typed one.
        return state.CanSwap ? [_screen.Pair(style, dontKnow, check), Secondary("DailyReview_DifferentWord", NativeDailyReviewAccess.Different, () => Swapping(true))]
            : [_screen.Pair(style, dontKnow, check)];
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
