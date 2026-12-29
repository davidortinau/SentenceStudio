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
internal sealed class DailyReviewComponent : Component, IActivityPage, IActivitySuspends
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
        var (subject, action, buttons) = Content(state, style);
        if (state.SaveFailed && state.Phase == NativePhase.Ready)
            subject.Insert(0, style.Alert(NativeDailyReviewAccess.Notice + ".save", _text["DailyReview_SaveFailed"], NativeMessageKind.Warning, compact: true));
        if (state.Notice is { } notice)
            subject.Insert(0, style.InlineMessage(NativeDailyReviewAccess.Notice, notice.Format(AppController.Text), notice.Kind, AppController.Text, compact: true));

        // A partly folded phone comes first: held upright it is narrower than two columns need.
        var phone = NativeDeviceIdiom.IsPhone;
        if (action.Count > 0 && _host.HingePartlyOpen())
            return Halves(subject, action, buttons, style);
        var wide = action.Count > 0 && !OperatingSystem.IsMacOS() && style.TextScale <= SideBySideMaxTextScale
            && style.ViewportWidth >= SideBySideMinWidth && (!phone || style.ViewportHeight >= SideBySidePhoneMinHeight);
        if (wide && phone)
            return Halves(subject, action, buttons, style);
        if (wide)
            return new HStack(NativeDailyReviewAccess.Screen + ".columns")
            {
                Alignment = VerticalAlignment.Top,
                Spacing = 0,
                Children = [Pane(NativeDailyReviewAccess.Subject, subject, [], style), Pane(NativeDailyReviewAccess.Action, action, buttons, style)],
            }.Frame(maxWidth: TabletMaxWidth).Frame(maxWidth: double.PositiveInfinity, maxHeight: double.PositiveInfinity)
                .Background(AppColors.Page.ToColor());
        return Pane(NativeDailyReviewAccess.Subject, [.. subject, .. action], buttons, style,
            OperatingSystem.IsMacOS() ? DesktopColumnMaxWidth : ColumnMaxWidth);
    }

    private Element Halves(List<Element> subject, List<Element> action, Element[] buttons, AppStyle style) =>
        new ArrangementView(NativeDailyReviewAccess.Screen + ".halves")
        {
            Style = "split",
            Children =
            [
                Pane(NativeDailyReviewAccess.Subject, subject, [], style).SplitArrangementLayoutRatio(0.5),
                Pane(NativeDailyReviewAccess.Action, action, buttons, style),
            ],
        }.Background(AppColors.Page.ToColor());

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

    private (List<Element> Subject, List<Element> Action, Element[] Buttons) Content(NativeDailyReviewState state, AppStyle style)
    {
        switch (state.Phase)
        {
            case NativePhase.Idle or NativePhase.Loading:
                return ([.. ActivityParts.Loading(NativeDailyReviewAccess.Loading, AppController.Text("Common_Loading"), style)], [], []);
            case NativePhase.Empty:
                return (
                [
                    Title(state, style),
                    style.Text(NativeDailyReviewAccess.Empty, _text[state.Mode == DailyReviewMode.Conjugation ? "Conjugation_EmptyTitle" : "DailyReview_EmptyTitle"],
                        TextRole.Body1Strong, heading: true),
                    style.Text(NativeDailyReviewAccess.Empty + ".why", _text[state.Mode == DailyReviewMode.Conjugation ? "Conjugation_EmptyBody" : "DailyReview_EmptyBody"],
                        TextRole.Body1, AppTextTone.Secondary),
                ], [], [BackToStudy(style)]);
            case NativePhase.Ready when state.Review is { } review:
                return !review.Started ? Start(state, review, style)
                    : review.Finished ? Finish(state, review, style) : Step(state, state.Step!, style);
            default:
                List<Element> error = [style.InlineMessage(NativeDailyReviewAccess.Error, AppController.Text(state.ErrorKey ?? NativeText.UnexpectedError),
                    NativeMessageKind.Error, AppController.Text)];
                return (error, [], state.Phase == NativePhase.Error
                    ? [Primary(NativeDailyReviewAccess.Next, AppController.Text(NativeText.Retry), () => Fire(_presenter.RetryAsync), style), BackToStudy(style, AppButtonRole.Secondary)]
                    : [BackToStudy(style)]);
        }
    }

    private StyledText Title(NativeDailyReviewState state, AppStyle style) =>
        style.Text(NativeDailyReviewAccess.Title, AppController.Text(TitleKey), TextRole.Title1, heading: true);

    private Element BackToStudy(AppStyle style, AppButtonRole role = AppButtonRole.Primary) =>
        style.Button(NativeDailyReviewAccess.Done, _text["DailyReview_BackToStudy"], _host.Exit, role, fullWidth: true);

    // The announcement is what the last answer was: VoiceOver reads it once, when it changes.
    private Element Primary(string key, string title, Action action, AppStyle style, bool enabled = true, string announcement = "") =>
        style.Button(key, title, action, enabled: enabled, fullWidth: true, customAvailability: true,
            announcement: announcement, announcementRequest: _announcer.Request(announcement));

    private (List<Element>, List<Element>, Element[]) Start(NativeDailyReviewState state, DailyReviewState review, AppStyle style)
    {
        var subject = new List<Element> { Title(state, style) };
        if (review.ReturningCount > 0)
        {
            // How many, never which: naming them here would answer the first question.
            subject.Add(style.Text(NativeDailyReviewAccess.Returning, _text.Count("DailyReview_ComingBack", review.ReturningCount), TextRole.Body1Strong));
            subject.Add(style.Text(NativeDailyReviewAccess.Returning + ".why", _text["DailyReview_ComingBackBody"], TextRole.Body1, AppTextTone.Secondary));
        }
        var action = new List<Element>();
        if (review.Candidates.FirstOrDefault(word => word.WordId == review.PickWordId) is { } pick)
        {
            action.Add(style.Text(NativeDailyReviewAccess.Pick + ".title", _text.PickTitle(review), TextRole.Body1Strong, heading: true));
            var card = new List<Element>
            {
                style.Text(NativeDailyReviewAccess.Pick + ".word", pick.Target, TextRole.Title1, AppTextTone.Primary, speechLanguage: Speech, weight: 700),
                style.Text(NativeDailyReviewAccess.Pick + ".meaning", pick.Meaning, TextRole.Body1),
                style.Text(NativeDailyReviewAccess.Pick + ".why", _text.Count("DailyReview_PickWhy", pick.Misses), TextRole.Body2, AppTextTone.Secondary),
            };
            var others = review.Candidates.Where(word => word.WordId != review.PickWordId).ToArray();
            if (others.Length > 0 && !_swapping)
                card.Add(style.Button(NativeDailyReviewAccess.Different, _text["DailyReview_ChooseDifferent"], () =>
                {
                    _swapping = true;
                    _host.Publish();
                }, AppButtonRole.Secondary, fullWidth: true));
            action.Add(style.Card(NativeDailyReviewAccess.Pick, [.. card], spacing: LayoutMetrics.ItemGap));
            if (_swapping)
                action.AddRange(others.Select((word, index) => WordRow(word, index, null, () =>
                {
                    _swapping = false;
                    Fire(token => _presenter.SwapAsync(word.WordId, token));
                }, style)));
        }
        // The three parts are said in the order they come, the last of them after the pick.
        var end = action.Count > 0 ? action : subject;
        end.Add(style.Text(NativeDailyReviewAccess.Start + ".mix", _text["DailyReview_LastMix"], TextRole.Body1Strong));
        end.Add(style.Text(NativeDailyReviewAccess.Start + ".score", _text["DailyReview_NoScore"], TextRole.Body1, AppTextTone.Secondary));
        return (subject, action, [Primary(NativeDailyReviewAccess.Start, _text.Count("DailyReview_Start", state.Minutes),
            () => Fire(_presenter.BeginAsync), style)]);
    }

    /// <summary>A word to swap in, or to add: the word, its meaning and how often it was missed.</summary>
    private Element WordRow(DailyReviewCandidate word, int index, string? trailing, Action action, AppStyle style)
    {
        var id = $"{NativeDailyReviewAccess.Word}.{index}";
        var line = $"{word.Meaning} · {_text.Count("DailyReview_Missed", word.Misses)}";
        var row = new List<Element>
        {
            new Surface(id + ".lines")
            {
                Spacing = 2,
                FlexibleWidth = true,
                Children =
                [
                    style.Text(id + ".word", word.Target, TextRole.Body1Bold, speechLanguage: Speech),
                    style.Text(id + ".line", line, TextRole.Small, AppTextTone.Secondary),
                ],
            },
        };
        if (trailing is not null)
            row.Add(style.Text(id + ".add", trailing, TextRole.Body2Strong, AppTextTone.Primary));
        return Boxed(id, new Surface(id + ".row") { Axis = "horizontal", Spacing = LayoutMetrics.ItemGap, FlexibleWidth = true, Children = [.. row] },
            trailing is null ? $"{word.Target}, {line}" : $"{_text.Format("DailyReview_AddWord", word.Target)}, {line}", action, style);
    }

    /// <summary>A full-width choice: its own label, a border that says its state, and 44 points at least.</summary>
    private static Element Boxed(string id, Element label, string spoken, Action action, AppStyle style, bool enabled = true,
        bool selected = false, ColorPair? border = null, double minHeight = 52, string alignment = "leading")
    {
        // Answered, it is no longer a button: a disabled one would fade what the learner now has to read.
        Surface Box(string key, string accessibilityText = "") => new(key)
        {
            FlexibleWidth = true,
            AccessibilityText = accessibilityText,
            FrameAlignment = alignment,
            Alignment = alignment,
            MinHeight = minHeight,
            PaddingTop = 8,
            PaddingBottom = 8,
            PaddingLeading = 14,
            PaddingTrailing = 14,
            CornerRadius = 10,
            FillLight = (selected ? AppColors.Card : AppColors.Elevated).Light,
            FillDark = (selected ? AppColors.Card : AppColors.Elevated).Dark,
            BorderLight = (border ?? (selected ? AppColors.Primary : AppColors.Border)).Light,
            BorderDark = (border ?? (selected ? AppColors.Primary : AppColors.Border)).Dark,
            BorderWidth = border is not null || selected ? 2 : 1,
            Children = [label],
        };
        if (!enabled)
            return Box(id, spoken);
        return new ActionButton(id)
        {
            Style = "plain",
            FlexibleWidth = true,
            AccessibilityText = spoken,
            AccessibilitySelected = selected,
            Action = action,
            Children = [((Element)Box(id + ".box")).ContentShape(Shape.Rectangle)],
        };
    }

    private (List<Element>, List<Element>, Element[]) Finish(NativeDailyReviewState state, DailyReviewState review, AppStyle style)
    {
        var words = review.Steps.Select(step => step.WordId).Where(id => id.Length > 0).Distinct().Count();
        var subject = new List<Element>
        {
            style.Text(NativeDailyReviewAccess.Finish, _text["DailyReview_FinishTitle"], TextRole.Title1, heading: true),
        };
        if (state.Mode == DailyReviewMode.Conjugation)
        {
            subject.Add(style.Text(NativeDailyReviewAccess.Finish + ".body", _text.Count("Conjugation_FinishBody", words), TextRole.Body1));
            return (subject, [], [Primary(NativeDailyReviewAccess.More, _text["Conjugation_More"], () => Fire(_presenter.MoreAsync), style),
                BackToStudy(style, AppButtonRole.Secondary)]);
        }
        var quick = state.Mode == DailyReviewMode.QuickPass;
        subject.Add(style.Text(NativeDailyReviewAccess.Finish + ".body",
            quick ? _text["DailyReview_QuickFinishBody"] : _text.Count("DailyReview_FinishBody", words), TextRole.Body1));
        subject.Add(style.Text(NativeDailyReviewAccess.Finish + ".foot", _text[quick ? "DailyReview_QuickFinishFoot" : "DailyReview_FinishFoot"],
            TextRole.Body1, AppTextTone.Secondary));
        var action = new List<Element>();
        var index = 0;
        foreach (var group in _text.Returns(review))
        {
            action.Add(style.Text($"{NativeDailyReviewAccess.Finish}.group.{index}", group.Title, TextRole.Body1Strong, heading: true));
            foreach (var (word, meaning, note) in group.Words)
            {
                var id = $"{NativeDailyReviewAccess.FinishWord}.{index++}";
                action.Add(new Divider(id + ".divider"));
                action.Add(Line(id, word, meaning, note, style));
            }
        }
        return (subject, action, [BackToStudy(style)]);
    }

    private Element Line(string id, string word, string? meaning, string note, AppStyle style)
    {
        List<Element> lines = [style.Text(id + ".word", word, TextRole.Body1Bold, speechLanguage: Speech)];
        if (meaning is { Length: > 0 })
            lines.Add(style.Text(id + ".meaning", meaning, TextRole.Small, AppTextTone.Secondary));
        return new Surface(id)
        {
            Axis = "horizontal",
            Spacing = LayoutMetrics.ItemGap,
            FlexibleWidth = true,
            Children =
            [
                new Surface(id + ".lines") { FlexibleWidth = true, Children = [.. lines] },
                style.Text(id + ".note", note, TextRole.Body2, AppTextTone.Secondary),
            ],
        };
    }

    // ---- Steps --------------------------------------------------------------------------------

    private (List<Element>, List<Element>, Element[]) Step(NativeDailyReviewState state, DailyReviewStep step, AppStyle style)
    {
        var answer = state.Answer;
        var answered = state.IsAnswered;
        var feedback = _text.Feedback(step, answer);
        // Typing on a short screen: the prompt, field and Check all have to stay in view over the keyboard.
        var tight = state.Types && style.ViewportHeight < 800;
        var subject = new List<Element>
        {
            Progress(state, style, bare: tight && state.Answer.MustRetype),
            style.Text(NativeDailyReviewAccess.Instruction, _text.Instruction(step, LanguageName), TextRole.Body1Strong, heading: true),
        };
        if (step.Prompt.Length > 0 && step.Kind is not (DailyReviewStepKind.TypeForm or DailyReviewStepKind.SpotForms or DailyReviewStepKind.WhatChanged))
            subject.Add(Prompt(state, step.Prompt, step.PromptIsTarget, tight, style));
        else if (step.Kind is DailyReviewStepKind.TypeForm or DailyReviewStepKind.SpotForms)
            subject.Add(Prompt(state, step.Word, true, tight, style));
        // After a miss the answer and the field matter most: they push the hint out on a short screen.
        if (_text.Hint(step) is { Length: > 0 } hint && !state.PhraseLoading && !(tight && state.Answer.MustRetype))
            subject.Add(style.Text(NativeDailyReviewAccess.Hint, hint, TextRole.Body1, AppTextTone.Secondary));
        if (state.NotInThere)
            subject.Add(Panel(_text.Format("DailyReview_NotInThere", step.Word), _text["DailyReview_NotInThereBody"], NativeMessageKind.Warning, style));
        else if (feedback is not null)
            subject.Add(Panel(feedback.Title, string.Join("\n", new[] { feedback.Body, feedback.Model is { } model && !feedback.IsRight
                ? _text.Format("DailyReview_Example", model) : null }.Where(line => !string.IsNullOrWhiteSpace(line))),
                answer.Verdict == DailyReviewVerdict.NotJudged ? NativeMessageKind.Info : feedback.IsRight ? NativeMessageKind.Success : NativeMessageKind.Error, style));

        var action = new List<Element>();
        switch (step.Kind)
        {
            case DailyReviewStepKind.Meaning or DailyReviewStepKind.MeaningForm or DailyReviewStepKind.MixMeaning or DailyReviewStepKind.MixWord:
                action.AddRange(step.Options.Select((_, index) => Option(state, step, index, style)));
                break;
            case DailyReviewStepKind.SpotForms:
                action.Add(new VGrid(NativeDailyReviewAccess.Option + ".grid")
                {
                    Columns = style.TextScale > SideBySideMaxTextScale ? 1 : 2,
                    Spacing = LayoutMetrics.ItemGap,
                    RowSpacing = LayoutMetrics.ItemGap,
                    Children = [.. step.Options.Select((_, index) => FormTile(state, step, index, style))],
                });
                break;
            case DailyReviewStepKind.WhatChanged:
                action.Add(style.Text(NativeDailyReviewAccess.Row + ".why", _text.WhatChanged(step), TextRole.Body1));
                for (var i = 0; i < step.Rows.Length; i++)
                {
                    action.Add(new Divider($"{NativeDailyReviewAccess.Row}.{i}.divider"));
                    action.Add(Line($"{NativeDailyReviewAccess.Row}.{i}", step.Rows[i].Text, null,
                        _text[step.Rows[i].Changes ? "DailyReview_StemChanges" : "DailyReview_StemStays"], style));
                }
                break;
            case DailyReviewStepKind.Say:
                action.Add(Recorder(state, style));
                action.Add(style.Text(NativeDailyReviewAccess.Record + ".note", _text["DailyReview_SpeakingNotGraded"], TextRole.Body2, AppTextTone.Secondary));
                break;
            case DailyReviewStepKind.Offer:
                action.Add(style.Text(NativeDailyReviewAccess.Word + ".title", _text["DailyReview_OfferMore"], TextRole.Body1Strong));
                action.AddRange((state.CanAdd.IsDefault ? [] : state.CanAdd).Select((word, index) => WordRow(word, index, _text["DailyReview_Add"],
                    () => Fire(token => _presenter.AddAsync(word.WordId, token)), style)));
                break;
            case DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence:
                action.Add(Field(state, step, style));
                break;
        }
        return (subject, action, Buttons(state, step, feedback, style));
    }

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

    private Element Prompt(NativeDailyReviewState state, string prompt, bool target, bool tight, AppStyle style)
    {
        if (state.PhraseLoading)
            return new Progress(NativeDailyReviewAccess.Prompt + ".loading") { Title = string.Empty, AccessibilityText = AppController.Text("Common_Loading") };
        // A sentence to say is smaller than a word, and a word is smaller while the keyboard is up.
        var text = style.Text(NativeDailyReviewAccess.Prompt, prompt, tight || prompt.Length > 14 ? TextRole.Title2 : TextRole.LargeTitle,
            AppTextTone.Primary, speechLanguage: target ? Speech : string.Empty, weight: 700);
        List<Element> row = [new Surface(NativeDailyReviewAccess.Prompt + ".frame") { FlexibleWidth = true, Children = [text] }];
        if (state.Audible is { } audible)
            row.Add(Circle(NativeDailyReviewAccess.Hear, state.Sound switch
            {
                NativeDailyReviewSound.Example => "stop.fill", NativeDailyReviewSound.Loading => "ellipsis", _ => "speaker.wave.2.fill",
            }, _text.Format("DailyReview_Hear", audible), () => Fire(_presenter.HearAsync), style, !state.IsRecording));
        return new Surface(NativeDailyReviewAccess.Prompt + ".row") { Axis = "horizontal", Spacing = LayoutMetrics.ItemGap, FlexibleWidth = true, Children = [.. row] };
    }

    private static ActionButton Circle(string id, string symbol, string label, Action action, AppStyle style, bool enabled = true, bool prominent = false)
    {
        var fill = prominent ? AppColors.Primary : AppColors.Elevated;
        var ink = prominent ? AppColors.OnPrimary : AppColors.Text;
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
                    Diameter = prominent ? 72 : LayoutMetrics.MinimumTouchHeight,
                    FillLight = fill.Light,
                    FillDark = fill.Dark,
                    BorderLight = AppColors.Border.Light,
                    BorderDark = AppColors.Border.Dark,
                    BorderWidth = prominent ? 0 : 1,
                    Children = [new AppSymbol(id + ".symbol") { Name = symbol, ColorLight = ink.Light, ColorDark = ink.Dark, Size = prominent ? 28 : 16, AccessibilityHidden = true }],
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

    private Element Option(NativeDailyReviewState state, DailyReviewStep step, int index, AppStyle style)
    {
        var option = step.Options[index];
        var id = $"{NativeDailyReviewAccess.Option}.{index}";
        var chosen = state.Answer.Chosen.Contains(index);
        List<Element> lines = [style.Text(id + ".text", option.Text, TextRole.Body1Strong, speechLanguage: step.PromptIsTarget ? string.Empty : Speech)];
        // Each wrong choice says what it was: that is where the learner sees the mix-up.
        if (state.IsAnswered && option.Note is { Length: > 0 } note)
            lines.Add(style.Text(id + ".note", note, TextRole.Small, AppTextTone.Secondary));
        List<Element> row = [new Surface(id + ".lines") { Spacing = 2, FlexibleWidth = true, Children = [.. lines] }];
        var mark = Mark(state, option, chosen);
        if (mark is { } shown)
            row.Add(AppStyle.Glyph(id + ".mark", shown.Symbol, shown.Color, size: 18));
        var spoken = string.Join(", ", new[] { option.Text, state.IsAnswered ? option.Note : null, mark?.Spoken }.Where(part => !string.IsNullOrEmpty(part)));
        return Boxed(id, new Surface(id + ".row") { Axis = "horizontal", Spacing = LayoutMetrics.ItemGap, FlexibleWidth = true, Children = [.. row] },
            spoken, () => Fire(token => _presenter.ChooseAsync(index, token)), style, !state.IsAnswered, chosen, mark?.Color);
    }

    private Element FormTile(NativeDailyReviewState state, DailyReviewStep step, int index, AppStyle style)
    {
        var option = step.Options[index];
        var id = $"{NativeDailyReviewAccess.Option}.{index}";
        var chosen = state.Answer.Chosen.Contains(index);
        var mark = Mark(state, option, chosen);
        // The second line is always there, so choosing a tile never moves the others.
        var second = mark?.Spoken ?? (chosen ? _text["DailyReview_Selected"] : " ");
        if (state.IsAnswered && !option.IsRight && option.Note is { Length: > 0 } note)
            second = note;
        return Boxed(id, new Surface(id + ".lines")
        {
            Alignment = "center",
            FrameAlignment = "center",
            FlexibleWidth = true,
            Children =
            [
                style.Text(id + ".text", option.Text, TextRole.Title3, speechLanguage: Speech),
                style.Text(id + ".note", second, TextRole.Small, AppTextTone.Secondary),
            ],
        }, string.Join(", ", new[] { option.Text, second.Trim() }.Where(part => part.Length > 0)),
            () => Fire(token => _presenter.ToggleAsync(index, token)), style, !state.IsAnswered, chosen, mark?.Color, 64, "center");
    }

    /// <summary>What an answered choice was, by symbol and words as well as colour.</summary>
    private (string Symbol, ColorPair Color, string Spoken)? Mark(NativeDailyReviewState state, DailyReviewOption option, bool chosen) =>
        !state.IsAnswered ? null
        : option.IsRight ? ("checkmark.circle.fill", AppColors.Success, _text["DailyReview_Correct"])
        : chosen ? ("xmark.circle.fill", AppColors.Danger, _text["DailyReview_YourChoice"]) : null;

    private Element Recorder(NativeDailyReviewState state, AppStyle style)
    {
        var label = _text[state.IsRecording ? "DailyReview_Recording" : state.HasRecording ? "DailyReview_TapToRecordAgain" : "DailyReview_TapToRecord"];
        var rows = new List<Element>
        {
            Circle(NativeDailyReviewAccess.Record, state.IsRecording ? "stop.fill" : "mic.fill", label, () => Fire(_presenter.RecordAsync), style, prominent: true),
            style.Text(NativeDailyReviewAccess.Record + ".label", label, TextRole.Body1Strong),
        };
        if (state.HasRecording && !state.IsRecording)
            rows.Add(new Surface(NativeDailyReviewAccess.Record + ".compare")
            {
                Axis = "horizontal",
                Spacing = LayoutMetrics.ItemGap,
                Children =
                [
                    style.Button(NativeDailyReviewAccess.Hear + ".again", _text["DailyReview_PlayExample"], () => Fire(_presenter.HearAsync), AppButtonRole.Secondary,
                        selected: state.Sound == NativeDailyReviewSound.Example),
                    style.Button(NativeDailyReviewAccess.PlayMine, _text["DailyReview_PlayMine"], () => Fire(_presenter.PlayMineAsync), AppButtonRole.Secondary,
                        selected: state.Sound == NativeDailyReviewSound.Mine),
                ],
            });
        return style.Card(NativeDailyReviewAccess.Record + ".card", [new Surface(NativeDailyReviewAccess.Record + ".rows")
        {
            Spacing = LayoutMetrics.PageGap,
            Alignment = "center",
            FrameAlignment = "center",
            FlexibleWidth = true,
            Children = [.. rows],
        }]);
    }

    private Element Field(NativeDailyReviewState state, DailyReviewStep step, AppStyle style)
    {
        var sentence = step.Kind == DailyReviewStepKind.Sentence;
        var retype = state.Answer.MustRetype;
        var placeholder = retype ? _text["DailyReview_TypeTheAnswer"] : _text.Format(sentence ? "DailyReview_YourSentence" : "DailyReview_YourAnswer", LanguageName);
        // What was sent stays readable once it is answered; the field itself is only for typing.
        if (!state.Types)
            return Labelled(style, placeholder, style.Text(NativeDailyReviewAccess.Input, state.Answer.Input.Length > 0 ? state.Answer.Input : "–",
                TextRole.Body1, speechLanguage: Speech));
        return style.InputBox(NativeDailyReviewAccess.Input + ".box", ActivityParts.Field(NativeDailyReviewAccess.Input, placeholder, state.Answer.Draft,
            text =>
            {
                var before = string.IsNullOrWhiteSpace(_state.Answer.Draft) || _state.NotInThere;
                _presenter.SetDraft(text);
                _state = _presenter.State;
                // Check turns on with the first letter; the other letters need no redraw.
                if (before != string.IsNullOrWhiteSpace(text))
                    _host.Publish();
            }, Check, enabled: !state.IsGrading, focused: _focused, focusChanged: focused =>
            {
                if (_focused == focused)
                    return;
                _focused = focused;
                _host.Publish();
            }, Speech));
    }

    private static Element Labelled(AppStyle style, string caption, Element value) => new Surface(NativeDailyReviewAccess.Input + ".answered")
    {
        Spacing = 2,
        FlexibleWidth = true,
        Children = [style.Text(NativeDailyReviewAccess.Input + ".caption", caption, TextRole.Small, AppTextTone.Secondary), value],
    };

    private void Check()
    {
        if (!string.IsNullOrWhiteSpace(_state.Answer.Draft))
            Fire(_presenter.CheckAsync);
    }

    private Element[] Buttons(NativeDailyReviewState state, DailyReviewStep step, DailyReviewFeedback? feedback, AppStyle style)
    {
        var announcement = state.NotInThere ? _text.Format("DailyReview_NotInThere", step.Word)
            : feedback is null ? string.Empty : $"{feedback.Title}. {feedback.Body}";
        Element Next(string key, bool enabled = true) => Primary(NativeDailyReviewAccess.Next, _text[key], () => Fire(_presenter.NextAsync), style, enabled, announcement);
        Element Secondary(string key, string id, Action action) => style.Button(id, _text[key], action, AppButtonRole.Secondary, !state.IsGrading, fullWidth: true);
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged:
                return [Next("DailyReview_Next")];
            case DailyReviewStepKind.Offer:
                return [Next("DailyReview_FinishWithMix")];
            case DailyReviewStepKind.Say:
                return state.HasRecording || state.IsRecording ? [Next("DailyReview_Next", !state.IsRecording)]
                    : [Secondary("DailyReview_CantSpeak", NativeDailyReviewAccess.Next, () => Fire(_presenter.NextAsync))];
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
            return [dontKnow];
        var ready = step.Kind == DailyReviewStepKind.SpotForms ? !state.Answer.Chosen.IsEmpty : !string.IsNullOrWhiteSpace(state.Answer.Draft);
        Element check = state.IsGrading ? ActivityParts.BusyButton(NativeDailyReviewAccess.Check, _text["DailyReview_Grading"], style)
            : Primary(NativeDailyReviewAccess.Check, _text["DailyReview_Check"], Check, style, ready, announcement);
        if (step.Kind == DailyReviewStepKind.SpotForms)
            check = Primary(NativeDailyReviewAccess.Check, _text["DailyReview_Check"], () => Fire(_presenter.CheckAsync), style, ready);
        return [Pair(style, dontKnow, check)];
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
