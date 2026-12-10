using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// The Word Association page (source WordAssociationScreen): the word header and its clue list
// over the docked clue bar (field, add, Grade Clues, previous / position / Next or Finish), and
// the round summary.
internal sealed class WordAssociationComponent : Component, INextActivity
{
    private readonly NextActivityHost _host;
    private readonly NativeWordAssociationPresenter _presenter;
    private NativeWordAssociationState _state = new(NativePhase.Loading);
    private long _toastClosedId;
    private bool _inputFocused;

    internal WordAssociationComponent(NextActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeWordAssociationPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeWordAssociationText.Title;

    Component INextActivity.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => NextApplicationController.Text(key);

    private void OnStateChanged(NativeWordAssociationState state)
    {
        _state = state;
        _host.Publish();
    }

    private void Fire(Func<CancellationToken, Task<NativeWordAssociationState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeWordAssociationState>> action)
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
            _host.Logger?.LogError(ex, "Next Word Association action failed.");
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
        if (state.Phase is NativePhase.Ready or NativePhase.Empty or NativePhase.Summary
            && NextActivityParts.Banners(NativeWordAssociationAccess.Notices, NativeWordAssociationAccess.Notice,
                NativeMessages.Banners(state.Notices), style, () => Fire(_presenter.DismissNoticesAsync),
                NativeWordAssociationAccess.DismissNotices, Text(NativeWordAssociationText.Dismiss)) is { } banners)
            items.Add(banners);
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                items.AddRange(NextActivityParts.Loading(NativeWordAssociationAccess.Loading,
                    Text(NativeWordAssociationText.Loading), style));
                break;
            case NativePhase.Summary:
                items.Add(Summary(state, style));
                break;
            case NativePhase.Ready:
                items.Add(WordHeader(state, style));
                items.Add(ClueList(state, style));
                break;
            default:
                var empty = state.Phase == NativePhase.Empty;
                items.AddRange(NextActivityParts.EmptyOrError(empty,
                    empty ? NativeWordAssociationAccess.Empty : NativeWordAssociationAccess.Error,
                    Text(state.ErrorKey ?? NativeWordAssociationText.NoVocabulary),
                    NativeWordAssociationAccess.EmptyBack, _host.Exit, style));
                break;
        }
        var scroll = NextActivityParts.Page(NativeWordAssociationAccess.Screen, "native.word-association.content",
            Text(NativeWordAssociationText.Title), items, style,
            centered: false, clearFocus: ClearFocus);
        // The root stays the same BottomInset on every path; only Ready adds the clue bar.
        var inset = new AppBottomInset("native.word-association.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = state.Phase == NativePhase.Ready ? [scroll, InputBar(state, style)] : [scroll],
        };
        var toast = NativeMessages.LatestToast(state.Notices) is { } latest && latest.Id > _toastClosedId
            ? latest : null;
        return style.MessageToast("native.word-association.toast", toast, id =>
        {
            if (id <= _toastClosedId)
                return;
            _toastClosedId = id;
            _host.Publish();
        }, inset);
    }

    private static Surface WordHeader(NativeWordAssociationState state, NextStyle style)
    {
        var rows = new List<Element>
        {
            style.Text(NativeWordAssociationAccess.Progress, string.Format(CultureInfo.CurrentCulture,
                Text(NativeWordAssociationText.Word), state.Index + 1, state.WordCount), SourceTextRole.Body2,
                NextTextTone.Secondary),
            style.Text(NativeWordAssociationAccess.Target, state.TargetTerm, SourceTextRole.Display, heading: true,
                speechLanguage: "ko-KR"),
        };
        if (!string.IsNullOrEmpty(state.NativeTerm))
            rows.Add(style.Text(NativeWordAssociationAccess.NativeTerm, state.NativeTerm, SourceTextRole.Body1,
                NextTextTone.Secondary));
        return new Surface("native.word-association.header")
        {
            Spacing = 4,
            FlexibleWidth = true,
            Alignment = "leading",
            FrameAlignment = "leading",
            Children = [.. rows],
        };
    }

    private Surface ClueList(NativeWordAssociationState state, NextStyle style)
    {
        var rows = new List<Element>();
        if (state.ShowsInstructions)
            rows.Add(new Surface(NativeWordAssociationAccess.Instructions)
            {
                Spacing = 4,
                FlexibleWidth = true,
                Alignment = "leading",
                FrameAlignment = "leading",
                Children =
                [
                    style.Text(NativeWordAssociationAccess.Instructions + ".write",
                        Text(NativeWordAssociationText.WriteClues), SourceTextRole.Body2, NextTextTone.Secondary),
                    style.Text(NativeWordAssociationAccess.Instructions + ".bonus",
                        Text(NativeWordAssociationText.ClueBonus), SourceTextRole.Small, NextTextTone.Secondary),
                ],
            });
        if (!state.Clues.IsDefaultOrEmpty)
            foreach (var clue in state.Clues)
                rows.Add(ClueRow(clue, state, style));
        if (state.IsGrading)
            rows.Add(new Surface(NativeWordAssociationAccess.Grading)
            {
                Axis = "horizontal",
                Spacing = 8,
                Alignment = "center",
                Children =
                [
                    new Progress(NativeWordAssociationAccess.Grading + ".progress")
                    {
                        Title = string.Empty,
                        AccessibilityText = Text(NativeWordAssociationText.GradingClues),
                    },
                    style.Text(NativeWordAssociationAccess.Grading + ".text",
                        Text(NativeWordAssociationText.GradingClues), SourceTextRole.Body2, NextTextTone.Secondary),
                ],
            });
        if (state.HasGraded)
            rows.Add(style.Text(NativeWordAssociationAccess.WordScore, string.Format(CultureInfo.CurrentCulture,
                Text(NativeWordAssociationText.WordScore), state.WordScore, state.WordMax), SourceTextRole.Body1Strong));
        return new Surface("native.word-association.clues")
        {
            Spacing = 8,
            FlexibleWidth = true,
            Alignment = "leading",
            FrameAlignment = "leading",
            Children = [.. rows],
        };
    }

    private Surface ClueRow(NativeWordAssociationClue clue, NativeWordAssociationState state, NextStyle style)
    {
        var id = clue.AccessibilityId;
        var appearance = style.Appearance;
        if (!clue.Graded)
            return new Surface(id)
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Alignment = "center",
                Children =
                [
                    new AppSymbol($"{id}.status")
                    {
                        Name = "clock",
                        ColorLight = AppColors.Secondary.Light,
                        ColorDark = AppColors.Secondary.Dark,
                        ImageScale = NextStyle.SourceImageScale,
                        AccessibilityText = Text(NativeWordAssociationText.Pending),
                    },
                    new Surface($"{id}.text.frame")
                    {
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Children = [style.Text($"{id}.text", clue.Text, SourceTextRole.Body1)],
                    },
                    new ActionButton($"{id}.remove")
                    {
                        ImageScale = NextStyle.SourceImageScale,
                        Style = "bordered",
                        IsEnabled = !state.IsGrading,
                        Children = [TallIcon($"{id}.remove.label", "xmark")],
                        ForegroundLight = appearance.Danger.Light,
                        ForegroundDark = appearance.Danger.Dark,
                        AccessibilityText = $"{Text(NativeWordAssociationText.RemoveClue)} {clue.Text}",
                        Action = () => Fire(token => _presenter.RemoveClueAsync(clue.Index, token)),
                    },
                ],
            };
        var line = new List<Element> { style.Text($"{id}.text", clue.Text, SourceTextRole.Body1) };
        if (clue.ShowsDouble)
            line.Add(new Surface($"{id}.double")
            {
                PaddingTop = 2,
                PaddingBottom = 2,
                PaddingLeading = 6,
                PaddingTrailing = 6,
                CornerRadius = appearance.BootstrapRadius,
                FillLight = AppColors.Primary.Light,
                FillDark = AppColors.Primary.Dark,
                BorderLight = AppColors.Primary.Light,
                BorderDark = AppColors.Primary.Dark,
                BorderWidth = 1,
                AccessibilityText = Text(NativeWordAssociationText.DoublePoints),
                Children = [style.Text($"{id}.double.text", "2x", SourceTextRole.BadgeSmall, NextTextTone.OnPrimary)],
            });
        var body = new List<Element>
        {
            new Surface($"{id}.line") { Axis = "horizontal", Spacing = 6, Alignment = "center", Children = [.. line] },
        };
        if (!string.IsNullOrEmpty(clue.Explanation))
            body.Add(style.Text($"{id}.explanation", clue.Explanation, SourceTextRole.Small, NextTextTone.Secondary));
        if (clue.ShowsCorrection)
            body.Add(style.Text($"{id}.corrected", string.Format(CultureInfo.CurrentCulture,
                Text(NativeWordAssociationText.Corrected), clue.CorrectedText), SourceTextRole.Small,
                NextTextTone.Secondary));
        return new Surface(id)
        {
            Axis = "horizontal",
            Spacing = 8,
            FlexibleWidth = true,
            Alignment = "center",
            Children =
            [
                new AppSymbol($"{id}.status")
                {
                    Name = clue.Related ? "checkmark.circle.fill" : "xmark.circle.fill",
                    ColorLight = clue.Related ? AppColors.Success.Light : AppColors.Danger.Light,
                    ColorDark = clue.Related ? AppColors.Success.Dark : AppColors.Danger.Dark,
                    ImageScale = NextStyle.SourceImageScale,
                    AccessibilityText = Text(clue.Related ? NativeWordAssociationText.Related
                        : NativeWordAssociationText.NotRelated),
                },
                new Surface($"{id}.body")
                {
                    Spacing = 2,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    FrameAlignment = "leading",
                    Children = [.. body],
                },
            ],
        };
    }

    private Surface InputBar(NativeWordAssociationState state, NextStyle style)
    {
        var placeholder = Text(NativeWordAssociationText.TypeClue);
        var field = NextActivityParts.Field(NativeWordAssociationAccess.Input, placeholder, state.Draft, value =>
        {
            // Store only; re-render only when Add availability changes (keeps a Hangul composition).
            var before = _state.CanAddClue;
            _presenter.SetDraft(value);
            _state = _state with { Draft = value };
            if (_state.CanAddClue != before)
                _host.Publish();
        }, AddClue, !state.IsGrading, _inputFocused, ChangeFocus);
        var add = style.Button(NativeWordAssociationAccess.Add, string.Empty, AddClue, enabled: state.CanAddClue,
            symbol: "plus", accessibilityText: Text(NativeWordAssociationText.AddClue), customAvailability: true,
            horizontalPadding: 14, imageScale: NextStyle.SourceImageScale);
        var rows = new List<Element>
        {
            new Surface("native.word-association.input.row")
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Alignment = "center",
                Children = [style.InputBox("native.word-association.input.box", field), add],
            },
        };
        if (state.HasUngraded)
            rows.Add(style.Button(NativeWordAssociationAccess.Grade, Text(NativeWordAssociationText.GradeClues),
                () => Fire(_presenter.GradeAsync), enabled: state.CanGrade,
                symbol: "checkmark.circle", customAvailability: true, iconSpacing: 4));
        // Source issue 463: Next / Finish round keeps its own width at the default text size and
        // below; above it the label wraps inside the row.
        var keepsWidth = AdvanceKeepsItsWidth(style.DynamicType);
        var advance = state.IsLastWord
            ? style.Button(NativeWordAssociationAccess.Finish, Text(NativeWordAssociationText.FinishRound),
                () => Fire(_presenter.FinishAsync), enabled: state.CanAdvance, customAvailability: true,
                fixedWidth: keepsWidth)
            : style.Button(NativeWordAssociationAccess.Next, Text(NativeWordAssociationText.Next),
                () => Fire(_presenter.NextAsync), NextButtonRole.Secondary, state.CanAdvance,
                customAvailability: true, fixedWidth: keepsWidth);
        rows.Add(new Surface("native.word-association.nav")
        {
            Axis = "horizontal",
            FlexibleWidth = true,
            Alignment = "center",
            Children =
            [
                new ActionButton(NativeWordAssociationAccess.Previous)
                {
                    ImageScale = NextStyle.SourceImageScale,
                    Style = "bordered",
                    IsEnabled = state.CanPrevious,
                    Children = [TallIcon(NativeWordAssociationAccess.Previous + ".label", "chevron.left")],
                    AccessibilityText = Text(NativeWordAssociationText.Previous),
                    Action = () => Fire(_presenter.PreviousAsync),
                },
                new Surface(NativeWordAssociationAccess.Position + ".frame")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "center",
                    Children =
                    [
                        style.Text(NativeWordAssociationAccess.Position, string.Format(CultureInfo.CurrentCulture,
                            "{0} / {1}", state.Index + 1, state.WordCount), SourceTextRole.Body2,
                            NextTextTone.Secondary),
                    ],
                },
                advance,
            ],
        });
        return NextActivityParts.DockedBar("native.word-association.input-bar", [.. rows], style);
    }

    /// <summary>Source AdvanceKeepsItsWidth: up to the default ("large") system text size.</summary>
    internal static bool AdvanceKeepsItsWidth(int dynamicType) => dynamicType <= 3;

    private void AddClue()
    {
        if (!_state.CanAddClue)
            return;
        // The released app's keyboard is closed after Add (measured), so the field gives up focus.
        ClearFocus();
        Fire(_presenter.AddClueAsync);
    }

    // The released bridge puts the 44-pt minimum on the button label (SwiftUINode.swift buttonLabel), so
    // the bordered capsule grows to it; a frame outside the Button only adds space around a short capsule.
    private static Element TallIcon(string key, string symbol) =>
        ((Element)new AppSymbol(key) { Name = symbol, ImageScale = NextStyle.SourceImageScale, AccessibilityHidden = true })
            .Frame(minHeight: SourceUiLayout.MinimumTouchHeight)
            .ContentShape(Shape.Rectangle);

    private Surface Summary(NativeWordAssociationState state, NextStyle style)
    {
        var appearance = style.Appearance;
        Surface Stat(string value, string key, SourceColorPair color, string id) =>
            NextActivityParts.Stat(id, value, Text(key), color, style, 0);
        var rows = new List<Element>
        {
            NextActivityParts.Heading("native.word-association.summary.title", "trophy",
                Text(NativeWordAssociationText.RoundComplete), style),
            // Source style.Card(stats, maxWidth: 340) (Features/Activities/WordAssociationScreen.cs:407).
            NextActivityParts.StatsCard("native.word-association.summary.stats",
            [
                Stat(state.TotalRelated.ToString(CultureInfo.CurrentCulture), NativeWordAssociationText.Related,
                    appearance.Success, NativeWordAssociationAccess.SummaryRelated),
                Stat((state.TotalClues - state.TotalRelated).ToString(CultureInfo.CurrentCulture),
                    NativeWordAssociationText.NotRelated, appearance.Danger,
                    NativeWordAssociationAccess.SummaryNotRelated),
                Stat(state.TotalScore.ToString(CultureInfo.CurrentCulture), NativeWordAssociationText.Score,
                    appearance.Primary, NativeWordAssociationAccess.SummaryScore),
            ], 32, SourceUiLayout.CardInset, 340),
        };
        if (state.HighScore != NativeWordAssociationHighScore.None)
        {
            var allTime = state.HighScore == NativeWordAssociationHighScore.AllTime;
            var kind = allTime ? NativeMessageKind.Success : NativeMessageKind.Info;
            var ink = style.AlertColors(kind).Text;
            rows.Add(style.AlertPanel(NativeWordAssociationAccess.HighScore,
            [
                new Surface(NativeWordAssociationAccess.HighScore + ".row")
                {
                    Axis = "horizontal",
                    Spacing = 4,
                    Alignment = "center",
                    Children =
                    [
                        new AppSymbol(NativeWordAssociationAccess.HighScore + ".icon")
                        {
                            Name = allTime ? "star.fill" : "calendar.badge.plus",
                            ColorLight = ink.Light,
                            ColorDark = ink.Dark,
                            ImageScale = NextStyle.SourceImageScale,
                        },
                        style.Text(NativeWordAssociationAccess.HighScore + ".text",
                            Text(allTime ? NativeWordAssociationText.NewAllTimeHigh : NativeWordAssociationText.BestWeek),
                            SourceTextRole.Body2, color: ink),
                    ],
                },
            ], kind));
        }
        rows.Add(NextStyle.CenteredRow("native.word-association.play-again.frame",
            style.Button(NativeWordAssociationAccess.PlayAgain, Text(NativeWordAssociationText.PlayAgain),
                () => Fire(_presenter.PlayAgainAsync))));
        rows.Add(NextStyle.CenteredRow("native.word-association.done.frame",
            style.Button(NativeWordAssociationAccess.Done, Text(NativeWordAssociationText.Done), _host.Exit,
                NextButtonRole.Secondary)));
        return new Surface(NativeWordAssociationAccess.Summary)
        {
            Spacing = SourceUiLayout.PageGap,
            FlexibleWidth = true,
            Alignment = "center",
            FrameAlignment = "center",
            Children = [.. rows],
        };
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
