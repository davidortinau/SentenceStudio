using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI.Text.Input;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Services.DailyReview;
using ComposeButton = AndroidX.Compose.Button;
using ComposeScrollState = AndroidX.Compose.ScrollState;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Compose Daily Review, its quick pass and Conjugation (iOS DailyReviewComponent). Every step is
/// two groups, what is asked (the subject) and what is done about it (the action, with its buttons
/// at the bottom); only where they go changes with the window
/// (<see cref="NativeAdaptiveLayout.DailyReviewLayout"/>). The words, answers and recording are the
/// presenter's, so a fold or a rotation loses nothing. The field binds a Compose TextFieldValue
/// state, so typing (including Korean composition) never goes through a presenter publish.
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
        // The field takes the saved draft only when it is another field; a publish while typing never touches it.
        var field = state.Types ? $"{state.Step!.Id}:{state.Answer.MustRetype}" : null;
        if (field == _dailyReviewField)
            return;
        _dailyReviewField = field;
        DailyReviewDraft = new(ComposeExtensions.NewTextFieldValue(field is null ? string.Empty : state.Answer.Draft));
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

    private void CheckDailyReview()
    {
        if (!string.IsNullOrWhiteSpace(DailyReviewDraft.Value.Text))
            DailyReviewCommand((presenter, token) => presenter.CheckAsync(token));
    }

    // ---- Layout -------------------------------------------------------------------------------

    private sealed record DailyReviewParts(
        List<ComposableNode> Subject, List<ComposableNode> Action, List<ComposableNode> Buttons);

    private ComposableNode RenderDailyReview(AndroidVisualPalette palette)
    {
        var state = DailyReview;
        var title = Localize(ActivityTitleKey(_activityRoute));
        var header = ScreenHeader(title, palette, back: true, backAutomationId: NativeDailyReviewAccess.Back);
        if (header is TopAppBar bar)
            bar.Title = Heading(title, palette, 22,
                Modifier.TestTag(NativeDailyReviewAccess.Title).Semantics(semantics => semantics.Heading()));
        // A step typed on a tabletop is one column in the half that stands up.
        var window = WindowPosture;
        var above = NativeAdaptiveLayout.DailyReviewTypesAboveHinge(window, state.Types);
        var tight = NativeAdaptiveLayout.DailyReviewIsTight(WindowHeightDp, WindowFontScale, state.Types);
        var parts = DailyReviewContent(state, tight, palette);
        if (state.SaveFailed && state.Phase == NativePhase.Ready)
            parts.Subject.Insert(0, MessageBlock(DailyReviewWords["DailyReview_SaveFailed"], NativeMessageKind.Warning,
                palette, NativeDailyReviewAccess.Notice + ".save", compact: true));
        if (state.Notice is { } notice)
            parts.Subject.Insert(0, MessageBlock(notice.Format(Localize), notice.Kind, palette,
                NativeDailyReviewAccess.Notice, compact: true));
        var layout = NativeAdaptiveLayout.DailyReviewLayout(window, WindowFontScale);
        var split = layout == NativeDailyReviewLayout.Halves ? ContentFoldSplit() : null;
        // Each step, and its answer, starts at the top of its own scroll.
        var scrollKey = $"{state.Phase}:{state.Step?.Id}:{state.Answer.Verdict}";
        var spacing = tight ? 8 : 16;

        return new Composed(composer =>
        {
            var subjectScroll = composer.Remember(() => new ComposeScrollState(), scrollKey);
            var actionScroll = composer.Remember(() => new ComposeScrollState(), scrollKey);

            ComposableNode OneColumn(Modifier place) => DailyReviewPane(NativeDailyReviewAccess.Subject,
                [.. parts.Subject, .. parts.Action], parts.Buttons, place, subjectScroll, spacing,
                (int)NativeAdaptiveLayout.DailyReviewColumnWidth);
            ComposableNode Subject(Modifier place) => DailyReviewPane(NativeDailyReviewAccess.Subject,
                parts.Subject, [], place, subjectScroll, spacing);
            ComposableNode ActionSide(Modifier place) => DailyReviewPane(NativeDailyReviewAccess.Action,
                parts.Action, parts.Buttons, place, actionScroll, spacing);

            if (split is { } fold)
            {
                var book = fold.Axis == NativeHingeOrientation.Vertical;
                var alone = above || parts.Action.Count == 0;
                var first = new Column
                {
                    book ? Modifier.Width((int)Math.Round(fold.FirstDp)).FillMaxHeight()
                        : Modifier.FillMaxWidth().Height((int)Math.Round(fold.FirstDp)),
                    header,
                    alone ? OneColumn(Modifier.FillMaxWidth().Weight(1f)) : Subject(Modifier.FillMaxWidth().Weight(1f)),
                };
                var gap = (int)Math.Round(fold.GapDp);
                if (book)
                    return new Row
                    {
                        Modifier.FillMaxSize().TestTag(NativeDailyReviewAccess.Screen),
                        first,
                        gap >= 1 ? new Spacer(Modifier.Width(gap).FillMaxHeight()) : new VerticalDivider { Color = palette.Border },
                        alone ? new Spacer(Modifier.Weight(1f)) : ActionSide(Modifier.Weight(1f).FillMaxHeight()),
                    };
                return new Column
                {
                    Modifier.FillMaxSize().TestTag(NativeDailyReviewAccess.Screen),
                    first,
                    gap >= 1 ? new Spacer(Modifier.Height(gap).FillMaxWidth()) : new HorizontalDivider { Color = palette.Border },
                    alone ? new Spacer(Modifier.Weight(1f)) : ActionSide(Modifier.Weight(1f).FillMaxWidth()),
                };
            }
            var body = layout == NativeDailyReviewLayout.SideBySide && parts.Action.Count > 0
                ? new Row
                {
                    Modifier.WidthIn(max: (int)NativeAdaptiveLayout.DailyReviewMaxWidth).FillMaxWidth().Weight(1f)
                        .TestTag(NativeDailyReviewAccess.Screen + ".columns"),
                    Subject(Modifier.Weight(1f).FillMaxHeight()),
                    ActionSide(Modifier.Weight(1f).FillMaxHeight()),
                }
                : OneColumn(Modifier.FillMaxWidth().Weight(1f));
            // Over the keyboard of a phone on its side the bar gives its room to the field; the box in
            // its place keeps the field the same one, so it does not lose the keyboard.
            return new BoxWithConstraints(room => new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
            {
                Modifier.FillMaxSize(),
                new Box
                {
                    Modifier.FillMaxWidth(),
                    NativeAdaptiveLayout.DailyReviewHidesBar(room.MaxHeight.Value, state.Types) ? new Box() : header,
                },
                body,
            })
            {
                Modifier = Modifier.FillMaxSize().TestTag(NativeDailyReviewAccess.Screen),
            };
        });
    }

    /// <summary>One scrolling group with its buttons under it, over the keyboard when that is up.</summary>
    private static ComposableNode DailyReviewPane(string tag, IEnumerable<ComposableNode> items,
        List<ComposableNode> buttons, Modifier place, ComposeScrollState scroll, int spacing, int? maxWidth = null)
    {
        Modifier Fill() => maxWidth is { } max ? Modifier.WidthIn(max: max).FillMaxWidth() : Modifier.FillMaxWidth();
        var content = new Column(Arrangement.SpacedBy(spacing))
        {
            Fill().Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 8).TestTag(tag),
        };
        foreach (var item in items)
            content.Add(item);
        var pane = new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
        {
            place,
            new Column(Arrangement.Top, Alignment.Horizontal.CenterHorizontally)
            {
                Modifier.FillMaxWidth().Weight(1f).VerticalScroll(scroll),
                content,
            },
        };
        if (buttons.Count == 0)
            return pane;
        var bar = new Column(Arrangement.SpacedBy(8))
        {
            Fill().Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 8).TestTag(tag + ".buttons"),
        };
        foreach (var button in buttons)
            bar.Add(button);
        pane.Add(bar);
        return pane;
    }

    // ---- Content ------------------------------------------------------------------------------

    private DailyReviewParts DailyReviewContent(NativeDailyReviewState state, bool tight, AndroidVisualPalette palette)
    {
        switch (state.Phase)
        {
            case NativePhase.Idle or NativePhase.Loading:
                return new([StudyLoading(NativeDailyReviewAccess.Loading, palette)], [], []);
            case NativePhase.Empty:
                var key = state.Mode == DailyReviewMode.Conjugation ? "Conjugation_Empty" : "DailyReview_Empty";
                return new(
                [
                    Heading(DailyReviewWords[key + "Title"], palette, 18,
                        Modifier.TestTag(NativeDailyReviewAccess.Empty).Semantics(semantics => semantics.Heading())),
                    DailyReviewBody(DailyReviewWords[key + "Body"], NativeDailyReviewAccess.Empty + ".why", palette, secondary: true),
                ], [], [DailyReviewBackToStudy()]);
            case NativePhase.Ready when state.Review is { } review:
                return !review.Started ? DailyReviewStart(state, review, palette)
                    : review.Finished ? DailyReviewFinish(state, review, palette)
                    : DailyReviewStepParts(state, state.Step!, tight, palette);
            default:
                List<ComposableNode> error = [MessageBlock(Localize(state.ErrorKey ?? NativeText.UnexpectedError),
                    NativeMessageKind.Error, palette, NativeDailyReviewAccess.Error)];
                return new(error, [], state.Phase == NativePhase.Error
                    ? [
                        Action(Localize(NativeText.Retry), NativeDailyReviewAccess.Next,
                            () => DailyReviewCommand((presenter, token) => presenter.RetryAsync(token)), true),
                        DailyReviewBackToStudy(primary: false),
                    ]
                    : [DailyReviewBackToStudy()]);
        }
    }

    private static Text DailyReviewBody(string value, string tag, AndroidVisualPalette palette, bool secondary = false)
    {
        var text = Body(value, palette, secondary, Modifier.TestTag(tag));
        text.FontSize = new Sp(16);
        return text;
    }

    /// <summary>A line of its own size: the theme's line height is shorter than a large size, so wrapped lines would overlap.</summary>
    private static Text DailyReviewLarge(string value, string tag, int size, Color color, FontWeight weight) => new(value)
    {
        Modifier = Modifier.TestTag(tag),
        Color = color,
        FontSize = new Sp(size),
        LineHeight = new Sp(size * 1.3f),
        FontWeight = weight,
    };

    private static Text DailyReviewHeading(string value, string tag, AndroidVisualPalette palette, int size = 17)
    {
        var text = DailyReviewLarge(value, tag, size, palette.Text, FontWeight.SemiBold);
        text.Modifier = Modifier.TestTag(tag).Semantics(semantics => semantics.Heading());
        return text;
    }

    private ComposableNode DailyReviewBackToStudy(bool primary = true) =>
        Action(DailyReviewWords["DailyReview_BackToStudy"], NativeDailyReviewAccess.Done, ExitActivity, !Busy.Value, primary);

    private DailyReviewParts DailyReviewStart(NativeDailyReviewState state, DailyReviewState review,
        AndroidVisualPalette palette)
    {
        var subject = new List<ComposableNode>();
        if (review.ReturningCount > 0)
        {
            // How many, never which: naming them here would answer the first question.
            subject.Add(DailyReviewHeading(DailyReviewWords.Count("DailyReview_ComingBack", review.ReturningCount),
                NativeDailyReviewAccess.Returning, palette));
            subject.Add(DailyReviewBody(DailyReviewWords["DailyReview_ComingBackBody"],
                NativeDailyReviewAccess.Returning + ".why", palette, secondary: true));
        }
        var action = new List<ComposableNode>();
        if (review.Candidates.FirstOrDefault(word => word.WordId == review.PickWordId) is { } pick)
        {
            action.Add(DailyReviewHeading(DailyReviewWords.PickTitle(review),
                NativeDailyReviewAccess.Pick + ".title", palette));
            var card = new List<ComposableNode>
            {
                DailyReviewLarge(pick.Target, NativeDailyReviewAccess.Pick + ".word", 28, palette.Primary, FontWeight.Bold),
                DailyReviewBody(pick.Meaning, NativeDailyReviewAccess.Pick + ".meaning", palette),
                StudyCaption(DailyReviewWords.Count("DailyReview_PickWhy", pick.Misses), palette, NativeDailyReviewAccess.Pick + ".why"),
            };
            var others = review.Candidates.Where(word => word.WordId != review.PickWordId).ToArray();
            if (others.Length > 0 && !_dailyReviewSwapping)
                card.Add(Action(DailyReviewWords["DailyReview_ChooseDifferent"], NativeDailyReviewAccess.Different,
                    () => Publish(() => _dailyReviewSwapping = true), true, primary: false));
            action.Add(Card(palette, NativeDailyReviewAccess.Pick, [.. card]));
            if (_dailyReviewSwapping)
                action.AddRange(others.Select((word, index) => DailyReviewWordRow(word, index, null, () =>
                {
                    _dailyReviewSwapping = false;
                    DailyReviewCommand((presenter, token) => presenter.SwapAsync(word.WordId, token));
                }, palette)));
        }
        // The three parts are said in the order they come, the last of them after the pick.
        var end = action.Count > 0 ? action : subject;
        end.Add(DailyReviewHeading(DailyReviewWords["DailyReview_LastMix"], NativeDailyReviewAccess.Start + ".mix", palette));
        end.Add(DailyReviewBody(DailyReviewWords["DailyReview_NoScore"],
            NativeDailyReviewAccess.Start + ".score", palette, secondary: true));
        return new(subject, action, [Action(DailyReviewWords.Count("DailyReview_Start", state.Minutes),
            NativeDailyReviewAccess.Start, () => DailyReviewCommand((presenter, token) => presenter.BeginAsync(token)), true)]);
    }

    /// <summary>A word to swap in, or to add: the word, its meaning and how often it was missed.</summary>
    private static ComposableNode DailyReviewWordRow(DailyReviewCandidate word, int index, string? trailing,
        Action action, AndroidVisualPalette palette)
    {
        var id = $"{NativeDailyReviewAccess.Word}.{index}";
        var line = $"{word.Meaning} · {DailyReviewWords.Count("DailyReview_Missed", word.Misses)}";
        var row = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            new Column(Arrangement.SpacedBy(2))
            {
                Modifier.Weight(1f),
                DailyReviewLarge(word.Target, id + ".word", 17, palette.Text, FontWeight.Bold),
                StudyCaption(line, palette, id + ".line"),
            },
        };
        if (trailing is not null)
            row.Add(StudyStrong(trailing, palette, id + ".add", palette.Primary));
        return DailyReviewChoice(id, row, trailing is null ? $"{word.Target}, {line}"
            : $"{DailyReviewWords.Format("DailyReview_AddWord", word.Target)}, {line}", action, palette);
    }

    /// <summary>
    /// A full-width choice with a border that says its state. Answered, it is disabled but keeps its
    /// colours: that is when the learner reads it.
    /// </summary>
    private static ComposableNode DailyReviewChoice(string id, ComposableNode content, string spoken, Action action,
        AndroidVisualPalette palette, bool enabled = true, bool? selected = null, Color? border = null, int minHeight = 56) =>
        new Composed(composer =>
        {
            var chosen = selected == true;
            var fill = chosen ? palette.Card : palette.Elevated;
            var button = new ComposeButton(action, enabled: enabled)
            {
                Modifier = Modifier.FillMaxWidth().HeightIn(min: minHeight)
                    .Border(border is not null || chosen ? 2 : 1, border ?? (chosen ? palette.Primary : palette.Border),
                        AndroidVisualTheme.ControlRadius)
                    .TestTag(id)
                    .Semantics(semantics =>
                    {
                        semantics.ContentDescription(spoken);
                        if (selected is { } value)
                            semantics.Selected(value);
                    }),
                Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
                Colors = composer.ButtonColors(containerColor: fill, contentColor: palette.Text,
                    disabledContainerColor: fill, disabledContentColor: palette.Text),
                ContentPadding = new PaddingValues(14, 8),
            };
            button.Add(content);
            return button;
        });

    private DailyReviewParts DailyReviewFinish(NativeDailyReviewState state, DailyReviewState review,
        AndroidVisualPalette palette)
    {
        var words = review.Steps.Select(step => step.WordId).Where(id => id.Length > 0).Distinct().Count();
        var subject = new List<ComposableNode>
        {
            DailyReviewHeading(DailyReviewWords["DailyReview_FinishTitle"], NativeDailyReviewAccess.Finish, palette, 28),
        };
        if (state.Mode == DailyReviewMode.Conjugation)
        {
            subject.Add(DailyReviewBody(DailyReviewWords.Count("Conjugation_FinishBody", words),
                NativeDailyReviewAccess.Finish + ".body", palette));
            return new(subject, [],
            [
                Action(DailyReviewWords["Conjugation_More"], NativeDailyReviewAccess.More,
                    () => DailyReviewCommand((presenter, token) => presenter.MoreAsync(token)), true),
                DailyReviewBackToStudy(primary: false),
            ]);
        }
        var quick = state.Mode == DailyReviewMode.QuickPass;
        subject.Add(DailyReviewBody(quick ? DailyReviewWords["DailyReview_QuickFinishBody"]
            : DailyReviewWords.Count("DailyReview_FinishBody", words), NativeDailyReviewAccess.Finish + ".body", palette));
        subject.Add(DailyReviewBody(DailyReviewWords[quick ? "DailyReview_QuickFinishFoot" : "DailyReview_FinishFoot"],
            NativeDailyReviewAccess.Finish + ".foot", palette, secondary: true));
        var action = new List<ComposableNode>();
        var index = 0;
        foreach (var group in DailyReviewWords.Returns(review))
        {
            action.Add(DailyReviewHeading(group.Title, $"{NativeDailyReviewAccess.Finish}.group.{index}", palette));
            foreach (var (word, meaning, note) in group.Words)
                action.Add(DailyReviewLine($"{NativeDailyReviewAccess.FinishWord}.{index++}", word, meaning, note, palette));
        }
        return new(subject, action, [DailyReviewBackToStudy()]);
    }

    private static ComposableNode DailyReviewLine(string id, string word, string? meaning, string note,
        AndroidVisualPalette palette)
    {
        var lines = new Column(Arrangement.SpacedBy(2))
        {
            Modifier.Weight(1f),
            DailyReviewLarge(word, id + ".word", 17, palette.Text, FontWeight.Bold),
        };
        if (meaning is { Length: > 0 })
            lines.Add(StudyCaption(meaning, palette, id + ".meaning"));
        return new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth(),
            new HorizontalDivider { Color = palette.Border },
            new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(id),
                lines,
                StudyCaption(note, palette, id + ".note"),
            },
        };
    }

    // ---- Steps --------------------------------------------------------------------------------

    private DailyReviewParts DailyReviewStepParts(NativeDailyReviewState state, DailyReviewStep step, bool tight,
        AndroidVisualPalette palette)
    {
        var answer = state.Answer;
        var feedback = DailyReviewWords.Feedback(step, answer);
        var subject = new List<ComposableNode>();
        // On a phone on its side only the prompt, the right answer and the field fit over the keyboard.
        var veryShort = answer.MustRetype && NativeAdaptiveLayout.DailyReviewIsShort(WindowHeightDp, WindowFontScale);
        if (state.Progress is { } progress && !veryShort)
            subject.Add(DailyReviewProgressBars(progress, bare: tight && answer.MustRetype, palette));
        if (!veryShort)
            subject.Add(DailyReviewHeading(DailyReviewWords.Instruction(step, LanguageName(state.Language)),
                NativeDailyReviewAccess.Instruction, palette));
        if (step.Kind is DailyReviewStepKind.TypeForm or DailyReviewStepKind.SpotForms)
            subject.Add(DailyReviewPrompt(state, step.Word, tight, palette));
        else if (step.Prompt.Length > 0 && step.Kind != DailyReviewStepKind.WhatChanged)
            subject.Add(DailyReviewPrompt(state, step.Prompt, tight, palette));
        // After a miss the answer and the field matter most: they push the hint out on a short screen.
        if (DailyReviewWords.Hint(step) is { Length: > 0 } hint && !state.PhraseLoading && !(tight && answer.MustRetype))
            subject.Add(DailyReviewBody(hint, NativeDailyReviewAccess.Hint, palette, secondary: true));
        if (state.NotInThere)
            subject.Add(DailyReviewPanel(DailyReviewWords.Format("DailyReview_NotInThere", step.Word),
                DailyReviewWords["DailyReview_NotInThereBody"], NativeMessageKind.Warning, palette));
        else if (feedback is not null)
            subject.Add(DailyReviewPanel(feedback.Title,
                string.Join("\n", new[]
                {
                    feedback.Body,
                    feedback is { Model: { } model, IsRight: false } ? DailyReviewWords.Format("DailyReview_Example", model) : null,
                }.Where(line => !string.IsNullOrWhiteSpace(line))),
                answer.Verdict == DailyReviewVerdict.NotJudged ? NativeMessageKind.Info
                    : feedback.IsRight ? NativeMessageKind.Success : NativeMessageKind.Error, palette));

        var action = new List<ComposableNode>();
        switch (step.Kind)
        {
            case DailyReviewStepKind.Meaning or DailyReviewStepKind.MeaningForm or DailyReviewStepKind.MixMeaning
                or DailyReviewStepKind.MixWord:
                action.AddRange(step.Options.Select((_, index) => DailyReviewOptionRow(state, step, index, palette)));
                break;
            case DailyReviewStepKind.SpotForms:
                action.Add(DailyReviewFormTiles(state, step, palette));
                break;
            case DailyReviewStepKind.WhatChanged:
                action.Add(DailyReviewBody(DailyReviewWords.WhatChanged(step), NativeDailyReviewAccess.Row + ".why", palette));
                action.AddRange(step.Rows.Select((row, index) => DailyReviewLine($"{NativeDailyReviewAccess.Row}.{index}", row.Text,
                    null, DailyReviewWords[row.Changes ? "DailyReview_StemChanges" : "DailyReview_StemStays"], palette)));
                break;
            case DailyReviewStepKind.Say:
                action.Add(DailyReviewRecorder(state, palette));
                action.Add(StudyCaption(DailyReviewWords["DailyReview_SpeakingNotGraded"], palette, NativeDailyReviewAccess.Record + ".note"));
                break;
            case DailyReviewStepKind.Offer:
                action.Add(DailyReviewHeading(DailyReviewWords["DailyReview_OfferMore"], NativeDailyReviewAccess.Word + ".title", palette, 16));
                action.AddRange((state.CanAdd.IsDefault ? [] : state.CanAdd).Select((word, index) => DailyReviewWordRow(word, index,
                    DailyReviewWords["DailyReview_Add"],
                    () => DailyReviewCommand((presenter, token) => presenter.AddAsync(word.WordId, token)), palette)));
                break;
            case DailyReviewStepKind.Recall or DailyReviewStepKind.TypeForm or DailyReviewStepKind.Sentence:
                action.Add(DailyReviewInput(state, step, palette));
                break;
        }
        return new(subject, action, DailyReviewButtons(state, step));
    }

    // One bar for each stage, each with its share done; its words are the line under it.
    private static ComposableNode DailyReviewProgressBars(DailyReviewProgress progress, bool bare, AndroidVisualPalette palette)
    {
        var line = DailyReviewWords.Progress(progress);
        var bars = new Row(Arrangement.SpacedBy(6))
        {
            Modifier.FillMaxWidth(),
        };
        foreach (var (_, fraction) in progress.Stages)
        {
            var track = new Box
            {
                Modifier.Weight(1f).Height(5).Background(palette.Border, Shape.RoundedCorners(3)),
            };
            if (fraction > 0)
                track.Add(new Box
                {
                    Modifier.FillMaxWidth((float)Math.Clamp(fraction, 0, 1)).Height(5)
                        .Background(palette.Primary, Shape.RoundedCorners(3)),
                });
            bars.Add(track);
        }
        var column = new Column(Arrangement.SpacedBy(4))
        {
            Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Progress)
                .ClearAndSetSemantics(semantics => semantics.ContentDescription(line)),
            bars,
        };
        if (!bare)
            column.Add(StudyCaption(line, palette, NativeDailyReviewAccess.Progress + ".line"));
        return column;
    }

    private ComposableNode DailyReviewPrompt(NativeDailyReviewState state, string prompt, bool tight, AndroidVisualPalette palette)
    {
        if (state.PhraseLoading)
            return StudyLoading(NativeDailyReviewAccess.Prompt + ".loading", palette);
        // A sentence to say is smaller than a word, and a word is smaller while the keyboard is up.
        var text = DailyReviewLarge(prompt, NativeDailyReviewAccess.Prompt, tight || prompt.Length > 14 ? 24 : 34,
            palette.Primary, FontWeight.Bold);
        text.Modifier = Modifier.Weight(1f).TestTag(NativeDailyReviewAccess.Prompt);
        var row = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            text,
        };
        if (state.Audible is { } audible)
            row.Add(DailyReviewHear(state, DailyReviewWords.Format("DailyReview_Hear", audible), palette));
        return row;
    }

    private ComposableNode DailyReviewHear(NativeDailyReviewState state, string label, AndroidVisualPalette palette)
    {
        var enabled = !state.IsRecording;
        var playing = state.Sound == NativeDailyReviewSound.Example;
        var button = new IconButton(() => DailyReviewCommand((presenter, token) => presenter.HearAsync(token)), enabled: enabled)
        {
            Modifier = Modifier.Size(AndroidVisualTheme.ControlHeight)
                .Border(1, palette.Border, AndroidVisualTheme.ControlHeight / 2)
                .TestTag(NativeDailyReviewAccess.Hear)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.Selected(playing);
                }),
        };
        button.Add(state.Sound == NativeDailyReviewSound.Loading
            ? new CircularProgressIndicator { Modifier = Modifier.Size(20) }
            : new Icon(playing ? Resource.Drawable.ic_stop : Resource.Drawable.ic_volume_up, null)
            {
                Modifier = Modifier.Size(22),
                Tint = enabled ? palette.Text : palette.SecondaryText.WithOpacity(0.5f),
            });
        return button;
    }

    private static ComposableNode DailyReviewPanel(string title, string body, NativeMessageKind kind, AndroidVisualPalette palette)
    {
        const string id = NativeDailyReviewAccess.Feedback;
        var colors = palette.Alert(kind);
        var icon = kind switch
        {
            NativeMessageKind.Success => new Icon(Icons.Default.CheckCircle, null),
            NativeMessageKind.Info => new Icon(Icons.Default.Info, null),
            NativeMessageKind.Warning => new Icon(Icons.Default.Warning, null),
            _ => new Icon(Resource.Drawable.ic_error, null),
        };
        icon.Modifier = Modifier.Size(20);
        icon.Tint = colors.Text;
        var lines = new Column(Arrangement.SpacedBy(2))
        {
            Modifier.Weight(1f),
            DailyReviewLarge(title, id + ".title", 16, colors.Text, FontWeight.SemiBold),
        };
        if (body.Length > 0)
            lines.Add(new Text(body)
            {
                Modifier = Modifier.TestTag(id + ".body"),
                Color = colors.Text,
                FontSize = new Sp(14),
            });
        var surface = new Surface
        {
            Modifier = Modifier.FillMaxWidth().TestTag(id).Border(1, colors.Border, AndroidVisualTheme.ControlRadius),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
            Color = colors.Fill,
            ContentColor = colors.Text,
        };
        surface.Add(new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth().Padding(horizontal: 14, vertical: 8),
            icon,
            lines,
        });
        return surface;
    }

    private ComposableNode DailyReviewOptionRow(NativeDailyReviewState state, DailyReviewStep step, int index,
        AndroidVisualPalette palette)
    {
        var option = step.Options[index];
        var id = $"{NativeDailyReviewAccess.Option}.{index}";
        var chosen = state.Answer.Chosen.Contains(index);
        var mark = DailyReviewMark(state, option, chosen, palette);
        var lines = new Column(Arrangement.SpacedBy(2))
        {
            Modifier.Weight(1f),
            DailyReviewLarge(option.Text, id + ".text", 17, palette.Text, FontWeight.SemiBold),
        };
        // Each wrong choice says what it was: that is where the learner sees the mix-up.
        var second = state.IsAnswered ? DailyReviewJoin(" · ", mark?.Word, option.Note) : string.Empty;
        if (second.Length > 0)
            lines.Add(StudyCaption(second, palette, id + ".note"));
        var row = new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            lines,
        };
        if (mark is { } shown)
            row.Add(DailyReviewMarkIcon(shown.IsRight, shown.Color, 22));
        return DailyReviewChoice(id, row, DailyReviewJoin(", ", option.Text, second),
            () => DailyReviewCommand((presenter, token) => presenter.ChooseAsync(index, token)), palette,
            !state.IsAnswered, state.IsAnswered ? chosen : null, mark?.Color);
    }

    private ComposableNode DailyReviewFormTiles(NativeDailyReviewState state, DailyReviewStep step, AndroidVisualPalette palette)
    {
        var columns = WindowFontScale > NativeAdaptiveLayout.DailyReviewSideBySideMaxTextScale ? 1 : 2;
        var grid = new Column(Arrangement.SpacedBy(10))
        {
            Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Option + ".grid"),
        };
        for (var start = 0; start < step.Options.Length; start += columns)
        {
            var row = new Row(Arrangement.SpacedBy(10))
            {
                Modifier.FillMaxWidth(),
            };
            for (var index = start; index < start + columns; index++)
                row.Add(new Box
                {
                    Modifier.Weight(1f),
                    index < step.Options.Length ? DailyReviewFormTile(state, step, index, palette) : new Box(),
                });
            grid.Add(row);
        }
        return grid;
    }

    private ComposableNode DailyReviewFormTile(NativeDailyReviewState state, DailyReviewStep step, int index,
        AndroidVisualPalette palette)
    {
        var option = step.Options[index];
        var id = $"{NativeDailyReviewAccess.Option}.{index}";
        var chosen = state.Answer.Chosen.Contains(index);
        var mark = DailyReviewMark(state, option, chosen, palette);
        var second = state.IsAnswered
            ? DailyReviewJoin(" · ", mark?.Word, option.IsRight ? null : option.Note)
            : chosen ? DailyReviewWords["DailyReview_Selected"] : string.Empty;
        // The second line is always there, so choosing a tile never moves the others.
        var note = StudyCaption(second.Length > 0 ? second : " ", palette, id + ".note");
        note.Align = TextAlign.Center;
        var line = new Row(Arrangement.SpacedBy(4), Alignment.Vertical.CenterVertically);
        if (mark is { } shown)
            line.Add(DailyReviewMarkIcon(shown.IsRight, shown.Color, 16));
        line.Add(note);
        return DailyReviewChoice(id, new Column(Arrangement.SpacedBy(2), Alignment.Horizontal.CenterHorizontally)
        {
            DailyReviewLarge(option.Text, id + ".text", 20, palette.Text, FontWeight.SemiBold),
            line,
        }, DailyReviewJoin(", ", option.Text, state.IsAnswered ? second : string.Empty),
            () => DailyReviewCommand((presenter, token) => presenter.ToggleAsync(index, token)), palette,
            !state.IsAnswered, chosen, mark?.Color, 72);
    }

    private static string DailyReviewJoin(string separator, params string?[] parts) =>
        string.Join(separator, parts.Where(part => !string.IsNullOrWhiteSpace(part)));

    /// <summary>What an answered choice was, by symbol and words as well as colour.</summary>
    private static (bool IsRight, Color Color, string Word)? DailyReviewMark(NativeDailyReviewState state,
        DailyReviewOption option, bool chosen, AndroidVisualPalette palette) =>
        !state.IsAnswered ? null
        : option.IsRight ? (true, palette.Success, DailyReviewWords["DailyReview_Correct"])
        : chosen ? (false, palette.Danger, DailyReviewWords["DailyReview_YourChoice"]) : null;

    private static Icon DailyReviewMarkIcon(bool right, Color color, int size) =>
        new(right ? Icons.Default.CheckCircle : Icons.Default.Close, null)
        {
            Modifier = Modifier.Size(size),
            Tint = color,
        };

    private ComposableNode DailyReviewRecorder(NativeDailyReviewState state, AndroidVisualPalette palette)
    {
        var label = DailyReviewWords[state.IsRecording ? "DailyReview_Recording"
            : state.HasRecording ? "DailyReview_TapToRecordAgain" : "DailyReview_TapToRecord"];
        var record = new FilledIconButton(() => DailyReviewCommand((presenter, token) => presenter.RecordAsync(token)), enabled: true)
        {
            Modifier = Modifier.Size(72).TestTag(NativeDailyReviewAccess.Record)
                .Semantics(semantics => semantics.ContentDescription(label)),
        };
        record.Add(new Icon(state.IsRecording ? Resource.Drawable.ic_stop : Resource.Drawable.ic_mic, null)
        {
            Modifier = Modifier.Size(30),
            Tint = palette.OnPrimary,
        });
        var caption = DailyReviewLarge(label, NativeDailyReviewAccess.Record + ".label", 16, palette.Text, FontWeight.SemiBold);
        caption.Align = TextAlign.Center;
        var rows = new Column(Arrangement.SpacedBy(12), Alignment.Horizontal.CenterHorizontally)
        {
            Modifier.FillMaxWidth(),
            record,
            caption,
        };
        if (state.HasRecording && !state.IsRecording)
        {
            var compare = new FlowRow { Modifier.TestTag(NativeDailyReviewAccess.Record + ".compare") };
            compare.Add(DailyReviewPlay("DailyReview_PlayExample", NativeDailyReviewAccess.Hear + ".again",
                state.Sound == NativeDailyReviewSound.Example, (presenter, token) => presenter.HearAsync(token), palette));
            compare.Add(DailyReviewPlay("DailyReview_PlayMine", NativeDailyReviewAccess.PlayMine,
                state.Sound == NativeDailyReviewSound.Mine, (presenter, token) => presenter.PlayMineAsync(token), palette));
            rows.Add(compare);
        }
        return Card(palette, NativeDailyReviewAccess.Record + ".card", rows);
    }

    private ComposableNode DailyReviewPlay(string key, string id, bool playing,
        Func<NativeDailyReviewPresenter, CancellationToken, Task<NativeDailyReviewState>> command, AndroidVisualPalette palette)
    {
        var label = DailyReviewWords[key];
        var button = new OutlinedButton(onClick: () => DailyReviewCommand(command), enabled: true)
        {
            Modifier = Modifier.HeightIn(min: AndroidVisualTheme.ControlHeight).TestTag(id)
                .Semantics(semantics =>
                {
                    semantics.ContentDescription(label);
                    semantics.Selected(playing);
                }),
            Shape = Shape.RoundedCorners(AndroidVisualTheme.ControlRadius),
        };
        var content = new Row(Arrangement.SpacedBy(6), Alignment.Vertical.CenterVertically);
        if (playing)
            content.Add(new Icon(Resource.Drawable.ic_stop, null) { Modifier = Modifier.Size(18), Tint = palette.Primary });
        content.Add(new Text(label));
        button.Add(content);
        return new Box { Modifier.Padding(horizontal: 4), button };
    }

    /// <summary>
    /// The answer's field. Only this scope and Check read the text, so a letter redraws nothing else.
    /// It takes the keyboard when it appears, and again when the right answer has to be typed.
    /// </summary>
    private ComposableNode DailyReviewInput(NativeDailyReviewState state, DailyReviewStep step, AndroidVisualPalette palette)
    {
        var label = state.Answer.MustRetype ? DailyReviewWords["DailyReview_TypeTheAnswer"]
            : DailyReviewWords.Format(step.Kind == DailyReviewStepKind.Sentence ? "DailyReview_YourSentence" : "DailyReview_YourAnswer",
                LanguageName(state.Language));
        // What was sent stays readable once it is answered; the field itself is only for typing.
        if (!state.Types)
            return new Column(Arrangement.SpacedBy(2))
            {
                Modifier.FillMaxWidth(),
                StudyCaption(label, palette, NativeDailyReviewAccess.Input + ".caption"),
                DailyReviewBody(state.Answer.Input.Length > 0 ? state.Answer.Input : "–", NativeDailyReviewAccess.Input, palette),
            };
        var field = _dailyReviewField;
        var enabled = !state.IsGrading;
        var input = new Composed(composer =>
        {
            var focus = composer.Remember(() => new FocusRequester());
            var typed = DailyReviewDraft.Value.Text ?? string.Empty;
            composer.Effect(AndroidEffectKey.Of("native.daily-review.draft", field, typed), _ =>
            {
                if (SyncDailyReviewDraft() && _dailyReview is { } presenter)
                    PublishDailyReview(presenter);
                return Task.CompletedTask;
            });
            // Grading turns the field off; a sentence sent back afterwards is typed on.
            composer.Effect(AndroidEffectKey.Of("native.daily-review.focus", field, enabled), _ =>
            {
                if (enabled)
                    RequestFocusQuietly(focus);
                return Task.CompletedTask;
            });
            var keyboard = KeyboardOptionsCompanion.Default;
            return new OutlinedTextField(DailyReviewDraft, enabled: enabled, singleLine: true)
            {
                Modifier = Modifier.FillMaxWidth().FocusRequester(focus).TestTag(NativeDailyReviewAccess.Input)
                    .Semantics(semantics => semantics.ContentDescription(label)),
                Label = new Text(label),
                KeyboardOptions = keyboard.Copy(
                    keyboard.Capitalization, keyboard.AutoCorrectEnabled,
                    AndroidX.Compose.KeyboardType.Text,
                    AndroidX.Compose.ImeAction.Done,
                    keyboard.PlatformImeOptions, keyboard.ShowKeyboardOnFocus,
                    keyboard.HintLocales),
                KeyboardActions = KeyboardActionsHelper.Create(onDone: CheckDailyReview),
            };
        });
        // Another container for the retyped answer makes it another field, with its own keyboard connection.
        return state.Answer.MustRetype
            ? new Column { Modifier.FillMaxWidth(), input } : new Box { Modifier.FillMaxWidth(), input };
    }

    private List<ComposableNode> DailyReviewButtons(NativeDailyReviewState state, DailyReviewStep step)
    {
        ComposableNode Next(string key, bool enabled = true, bool primary = true) => Action(DailyReviewWords[key],
            NativeDailyReviewAccess.Next, () => DailyReviewCommand((presenter, token) => presenter.NextAsync(token)), enabled, primary);
        // Check follows the field on its own, so the other letters redraw nothing.
        ComposableNode CheckTyped() => new Composed(_ => Action(DailyReviewWords["DailyReview_Check"], NativeDailyReviewAccess.Check,
            CheckDailyReview, !string.IsNullOrWhiteSpace(DailyReviewDraft.Value.Text)));
        switch (step.Kind)
        {
            case DailyReviewStepKind.WhatChanged:
                return [Next("DailyReview_Next")];
            case DailyReviewStepKind.Offer:
                return [Next("DailyReview_FinishWithMix")];
            case DailyReviewStepKind.Say:
                return [state.HasRecording || state.IsRecording
                    ? Next("DailyReview_Next", !state.IsRecording) : Next("DailyReview_CantSpeak", primary: false)];
        }
        if (state.IsAnswered)
        {
            // Retyping the right answer: Check takes it, and Continue follows.
            var forward = state.Answer.MustRetype ? CheckTyped() : Next("DailyReview_Continue", state.CanGoOn);
            return state.CanOverride
                ? DailyReviewPair(Action(DailyReviewWords["VocabQuiz_IWasCorrect"], NativeDailyReviewAccess.Override,
                    () => DailyReviewCommand((presenter, token) => presenter.OverrideAsync(token)), true, primary: false), forward)
                : [forward];
        }
        var dontKnow = Action(DailyReviewWords["DailyReview_DontKnow"], NativeDailyReviewAccess.DontKnow,
            () => DailyReviewCommand((presenter, token) => presenter.DontKnowAsync(token)), !state.IsGrading, primary: false);
        if (step.Kind == DailyReviewStepKind.SpotForms)
            return DailyReviewPair(dontKnow, Action(DailyReviewWords["DailyReview_Check"], NativeDailyReviewAccess.Check,
                () => DailyReviewCommand((presenter, token) => presenter.CheckAsync(token)), !state.Answer.Chosen.IsEmpty));
        if (!state.Types)
            return [dontKnow];
        return DailyReviewPair(dontKnow, state.IsGrading
            ? Action(DailyReviewWords["DailyReview_Grading"], NativeDailyReviewAccess.Check, () => { }, false) : CheckTyped());
    }

    // Two buttons side by side, or one above the other when the text is too large for that.
    private List<ComposableNode> DailyReviewPair(ComposableNode first, ComposableNode second) =>
        WindowFontScale > NativeAdaptiveLayout.DailyReviewSideBySideMaxTextScale ? [first, second]
        :
        [
            new Row(Arrangement.SpacedBy(12), Alignment.Vertical.CenterVertically)
            {
                Modifier.FillMaxWidth().TestTag(NativeDailyReviewAccess.Action + ".pair"),
                new Box { Modifier.Weight(1f), first },
                new Box { Modifier.Weight(1f), second },
            },
        ];
}
