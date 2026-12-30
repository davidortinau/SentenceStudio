using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The Writing page (source WritingScreen): the graded sentence cards and the vocabulary blocks
// over the docked input bar (sentence field, translate, grade, count and End session).
internal sealed class WritingComponent : Component, IActivityPage, IActivityPractice
{
    private readonly ActivityHost _host;
    private readonly NativeWritingPresenter _presenter;
    private readonly HashSet<int> _expanded = [];
    private NativeWritingState _state = new(NativePhase.Loading);
    private long _toastClosedId;
    private bool _inputFocused;

    internal WritingComponent(ActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeWritingPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeWritingText.Title;

    Component IActivityPage.Component => this;

    public bool HasPracticed => _state.GradedCount > 0;

    public bool IsRoundOver => _state.Phase == NativePhase.Summary;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeWritingState state)
    {
        if (state.Sentences.IsDefaultOrEmpty)
            _expanded.Clear();
        _state = state;
        _host.Publish();
    }

    // Commands do not take the controller's busy gate: grading can take seconds and must not
    // disable Back; the presenter serializes them.
    private void Fire(Func<CancellationToken, Task<NativeWritingState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeWritingState>> action)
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
            _host.Logger?.LogError(ex, "Next Writing action failed.");
            _state = _state with { Notices = [new(NativeMessageKind.Error, NativeText.UnexpectedError)] };
        }
        _host.Publish();
    }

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
        // Errors and warnings stay inline until the next action; success and info are the toast.
        if (state.Phase is NativePhase.Ready or NativePhase.Empty
            && ActivityParts.Banners(NativeWritingAccess.Notices, NativeWritingAccess.Notice,
                NativeMessages.Banners(state.Notices), style, () => Fire(_presenter.DismissNoticesAsync),
                NativeWritingAccess.DismissNotices, Text(NativeWritingText.Dismiss)) is { } banners)
            items.Add(banners);
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                items.AddRange(ActivityParts.Loading(NativeWritingAccess.Loading,
                    Text(NativeWritingText.Loading), style));
                break;
            case NativePhase.Summary:
                items.Add(Summary(state, style));
                break;
            case NativePhase.Ready:
                if (!state.Sentences.IsDefaultOrEmpty)
                    items.Add(new Surface(NativeWritingAccess.Sentences)
                    {
                        Spacing = 8,
                        FlexibleWidth = true,
                        Children = [.. state.Sentences.Select(sentence => (Element)SentenceCard(sentence, style))],
                    });
                items.Add(Blocks(state, style));
                break;
            default:
                // Empty and Blocked offer only Go Back (source empty state).
                var empty = state.Phase == NativePhase.Empty;
                items.AddRange(ActivityParts.EmptyOrError(empty,
                    empty ? NativeWritingAccess.Empty : NativeWritingAccess.Error,
                    Text(state.ErrorKey ?? NativeWritingText.NoVocabulary), NativeWritingAccess.EmptyBack,
                    _host.Exit, style));
                break;
        }
        var scroll = ActivityParts.Page(NativeWritingAccess.Screen, "native.writing.content",
            Text(NativeWritingText.Title), items, style, clearFocus: ClearFocus);
        // The root stays the same BottomInset on every path; only Ready adds the input bar.
        var inset = new AppBottomInset("native.writing.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = state.Phase == NativePhase.Ready ? [scroll, InputBar(state, style)] : [scroll],
        };
        var toast = NativeMessages.LatestToast(state.Notices) is { } latest && latest.Id > _toastClosedId
            ? latest : null;
        return style.MessageToast("native.writing.toast", toast, id =>
        {
            if (id <= _toastClosedId)
                return;
            _toastClosedId = id;
            _host.Publish();
        }, inset);
    }

    private Surface SentenceCard(NativeWritingSentence sentence, AppStyle style)
    {
        var id = sentence.AccessibilityId;
        var left = new List<Element>
        {
            style.Text($"{id}.answer", sentence.Answer, TextRole.Body1),
        };
        if (!string.IsNullOrEmpty(sentence.RecommendedSentence))
            left.Add(new Surface($"{id}.suggested")
            {
                Axis = "horizontal",
                Spacing = 4,
                Alignment = "top",
                Children =
                [
                    style.Text($"{id}.suggested.label", Text(NativeWritingText.Suggested), TextRole.SmallStrong,
                        AppTextTone.Secondary),
                    style.Text($"{id}.suggested.text", sentence.RecommendedSentence, TextRole.Small,
                        AppTextTone.Secondary),
                ],
            });
        var scores = new List<Element>();
        if (sentence.Accuracy > 0)
            scores.Add(ActivityParts.Score($"{id}.accuracy", sentence.Accuracy, Text(NativeWritingText.Accuracy),
                style));
        if (sentence.Fluency > 0)
            scores.Add(ActivityParts.Score($"{id}.fluency", sentence.Fluency, Text(NativeWritingText.Fluency),
                style));
        var rows = new List<Element>
        {
            new Surface($"{id}.top")
            {
                Axis = "horizontal",
                Spacing = 16,
                FlexibleWidth = true,
                Alignment = "top",
                Children =
                [
                    new Surface($"{id}.text")
                    {
                        Spacing = 4,
                        FlexibleWidth = true,
                        Alignment = "leading",
                        FrameAlignment = "leading",
                        Children = [.. left],
                    },
                    new Surface($"{id}.scores") { Axis = "horizontal", Spacing = 16, Children = [.. scores] },
                ],
            },
        };
        if (sentence.HasDetails)
        {
            var expanded = _expanded.Contains(sentence.Index);
            rows.Add(new ActionButton($"{id}.details.toggle")
            {
                Style = "plain",
                AccessibilityText = Text(NativeWritingText.ShowDetails),
                AccessibilitySelected = expanded,
                Action = () =>
                {
                    if (!_expanded.Remove(sentence.Index))
                        _expanded.Add(sentence.Index);
                    _host.Publish();
                },
                Children =
                [
                    new Surface($"{id}.details.toggle.row")
                    {
                        Axis = "horizontal",
                        Spacing = 4,
                        Alignment = "center",
                        Children =
                        [
                            AppStyle.Glyph($"{id}.details.toggle.chevron",
                                expanded ? "chevron.down" : "chevron.right", AppColors.Text, imageScale: AppStyle.SourceImageScale),
                            style.Text($"{id}.details.toggle.text", Text(NativeWritingText.ShowDetails),
                                TextRole.Caption1, AppTextTone.Secondary),
                        ],
                    },
                ],
            });
            if (expanded)
            {
                var details = new List<Element>();
                if (!string.IsNullOrEmpty(sentence.AccuracyExplanation))
                    details.Add(Detail($"{id}.details.accuracy", $"{Text(NativeWritingText.Accuracy)}:",
                        sentence.AccuracyExplanation, style));
                if (!string.IsNullOrEmpty(sentence.FluencyExplanation))
                    details.Add(Detail($"{id}.details.fluency", $"{Text(NativeWritingText.Fluency)}:",
                        sentence.FluencyExplanation, style));
                details.Add(Detail($"{id}.details.notes", Text(NativeWritingText.Notes), sentence.GrammarNotes!,
                    style));
                rows.Add(new Surface($"{id}.details")
                {
                    Spacing = 4,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    Children = [.. details],
                });
            }
        }
        return style.Card(id, [.. rows], spacing: 8, padding: LayoutMetrics.CardInset);
    }

    private static Surface Detail(string id, string label, string value, AppStyle style) => new(id)
    {
        FlexibleWidth = true,
        Alignment = "leading",
        FrameAlignment = "leading",
        Children =
        [
            style.Text(id + ".label", label, TextRole.SmallStrong, AppTextTone.Secondary),
            style.Text(id + ".value", value, TextRole.Small, AppTextTone.Secondary),
        ],
    };

    private Surface Blocks(NativeWritingState state, AppStyle style)
    {
        var buttons = (state.Blocks.IsDefault ? [] : state.Blocks)
            .Select(block => (Element)style.Button(block.AccessibilityId, block.Text,
                () => Fire(token => _presenter.UseBlockAsync(block.Index, token)), AppButtonRole.Outline,
                accessibilityText: block.Text, fullWidth: true))
            .ToList();
        buttons.Add(style.Button(NativeWritingAccess.Shuffle, string.Empty, () => Fire(_presenter.ShuffleAsync),
            AppButtonRole.Secondary, symbol: "shuffle", accessibilityText: Text(NativeWritingText.Shuffle),
            fullWidth: true, imageScale: AppStyle.SourceImageScale));
        return new Surface(NativeWritingAccess.ChooseVocab)
        {
            Spacing = 8,
            FlexibleWidth = true,
            Alignment = "leading",
            Children =
            [
                style.Text("native.writing.choose.title", Text(NativeWritingText.ChooseVocab), TextRole.Body2,
                    AppTextTone.Secondary),
                new VGrid("native.writing.choose.grid")
                {
                    Columns = VocabColumns(style.ViewportWidth),
                    Spacing = 8,
                    RowSpacing = 8,
                    Children = [.. buttons],
                },
            ],
        };
    }

    /// <summary>Source LazyVGrid: 3 columns below 600 points, else 5.</summary>
    internal static int VocabColumns(double width) => width < 600 ? 3 : 5;

    private Surface InputBar(NativeWritingState state, AppStyle style)
    {
        var field = ActivityParts.Field(NativeWritingAccess.Input, Text(NativeWritingText.WriteSentence),
            state.Draft, value =>
            {
                // Store only; re-render only when Grade or Translate availability changes, so a
                // Hangul composition is not replaced on each key.
                var before = (_state.CanGrade, _state.CanTranslate);
                _presenter.SetDraft(value);
                _state = _state with { Draft = value };
                if ((_state.CanGrade, _state.CanTranslate) != before)
                    _host.Publish();
            }, Grade, true, _inputFocused, ChangeFocus);
        var translate = style.Button(NativeWritingAccess.Translate, string.Empty, () => Fire(_presenter.TranslateAsync),
            AppButtonRole.Secondary, state.CanTranslate, symbol: "character.bubble",
            accessibilityText: Text(NativeWritingText.Translate), customAvailability: true, horizontalPadding: 12,
            imageScale: AppStyle.SourceImageScale);
        // Source: the send icon on narrow screens, the "Grade" text from md up; a spinner while grading.
        var wide = style.ViewportWidth >= 768;
        Element grade = state.IsGrading
            ? ActivityParts.BusyButton(NativeWritingAccess.Grade, Text(NativeWritingText.Grade), style)
            : style.Button(NativeWritingAccess.Grade, wide ? Text(NativeWritingText.Grade) : string.Empty, Grade,
                enabled: state.CanGrade, symbol: wide ? string.Empty : "paperplane.fill",
                accessibilityText: Text(NativeWritingText.Grade), customAvailability: true, horizontalPadding: 14,
                imageScale: wide ? string.Empty : AppStyle.SourceImageScale);
        var footer = new List<Element>
        {
            style.Text(NativeWritingAccess.Count, string.Format(CultureInfo.CurrentCulture,
                Text(NativeWritingText.SentencesWritten), state.Sentences.IsDefault ? 0 : state.Sentences.Length),
                TextRole.Body2, AppTextTone.Secondary),
            new Surface("native.writing.footer.spacer") { FlexibleWidth = true },
        };
        if (state.CanEndSession)
            footer.Add(style.Button(NativeWritingAccess.EndSession, Text(NativeWritingText.EndSession),
                () => Fire(_presenter.EndSessionAsync), AppButtonRole.Secondary));
        return ActivityParts.DockedBar("native.writing.input-bar",
        [
            new Surface("native.writing.input.row")
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Alignment = "center",
                Children = [style.InputBox("native.writing.input.box", field), translate, grade],
            },
            new Surface("native.writing.footer")
            {
                Axis = "horizontal",
                FlexibleWidth = true,
                Alignment = "center",
                Children = [.. footer],
            },
        ], style);
    }

    private void Grade()
    {
        if (!_state.CanGrade)
            return;
        _inputFocused = false;
        Fire(_presenter.GradeAsync);
    }

    private Surface Summary(NativeWritingState state, AppStyle style)
    {
        var appearance = style.Appearance;
        Surface Stat(string value, string key, ColorPair color, string id) =>
            ActivityParts.Stat(id, value, Text(key), color, style, 0);
        return new Surface(NativeWritingAccess.Summary)
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            Alignment = "center",
            FrameAlignment = "center",
            Children =
            [
                ActivityParts.Heading("native.writing.summary.title", "text.book.closed",
                    Text(NativeWritingText.SessionComplete), style),
                // Source style.Card(stats, maxWidth: 340) (Features/Activities/WritingScreen.cs:350).
                ActivityParts.StatsCard("native.writing.summary.stats",
                [
                    Stat(state.GradedCount.ToString(CultureInfo.CurrentCulture), NativeWritingText.Graded,
                        appearance.Success, NativeWritingAccess.SummaryGraded),
                    Stat($"{state.AverageAccuracy}%", NativeWritingText.AvgAccuracy, appearance.Primary,
                        NativeWritingAccess.SummaryAccuracy),
                    Stat($"{state.AverageFluency}%", NativeWritingText.AvgFluency, appearance.InfoAlertText,
                        NativeWritingAccess.SummaryFluency),
                ], 32, LayoutMetrics.CardInset, 340),
                // An End session during grading shows the summary first; Continue waits for that grade.
                AppStyle.CenteredRow("native.writing.continue.frame", style.Button(NativeWritingAccess.Continue,
                    Text(NativeWritingText.ContinuePractice), () => Fire(_presenter.ContinueAsync),
                    enabled: state.CanContinue, customAvailability: true)),
                AppStyle.CenteredRow("native.writing.done.frame", style.Button(NativeWritingAccess.Done,
                    Text(NativeWritingText.Done), _host.Exit, AppButtonRole.Secondary)),
            ],
        };
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
