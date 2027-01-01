using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The Number Drill page (source NumberDrillScreen): the setup card, then one item card for each
// sub-mode with the feedback panel, the docked progress footer and the summary card.
internal sealed class NumberDrillComponent : Component, IActivityPage
{
    private const string KoreanSpeech = "ko-KR";
    private readonly ActivityHost _host;
    private readonly ActivityWait _wait;
    private readonly NativeNumberDrillPresenter _presenter;
    private NativeNumberDrillState _state = new(NativePhase.Loading);
    private bool _hintsOpen;
    private bool _inputFocused;
    private string? _itemKey;

    internal NumberDrillComponent(ActivityHost host)
    {
        _host = host;
        _wait = new(host.Publish);
        _presenter = host.Services.GetRequiredService<NativeNumberDrillPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeNumberDrillText.Title;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeNumberDrillState state)
    {
        _state = state;
        _host.Publish();
    }

    // Drill actions do not take the controller's busy gate: the presenter serializes them and
    // auto-advance pauses must not disable Back.
    private void Fire(Func<CancellationToken, Task<NativeNumberDrillState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeNumberDrillState>> action)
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
            _host.Logger?.LogError(ex, "Next Number Drill action failed.");
            _state = _state with { ErrorKey = NativeText.UnexpectedError };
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
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                var wide = ActivityWait.PageWidth(style, 640);
                items.Add(_wait.Said(NativeNumberDrillAccess.Loading, Text("Common_Loading"), style));
                for (var group = 0; group < 3; group++)
                {
                    items.Add(_wait.Bar($"{NativeNumberDrillAccess.Loading}.label.{group}", 0.35, 20, wide));
                    items.Add(_wait.Row($"{NativeNumberDrillAccess.Loading}.choices.{group}", 3, 44, wide, 22));
                }
                items.Add(_wait.Block(NativeNumberDrillAccess.Loading + ".start", wide, LayoutMetrics.MinimumTouchHeight, style.Appearance.ButtonRadius));
                break;
            case NativePhase.Empty:
            case NativePhase.Blocked:
            case NativePhase.Error:
                var empty = state.Phase == NativePhase.Empty;
                items.AddRange(ActivityParts.EmptyOrError(empty,
                    empty ? NativeNumberDrillAccess.Gate : NativeNumberDrillAccess.Error,
                    Text(state.ErrorKey ?? NativeNumberDrillText.Unavailable), NativeNumberDrillAccess.GateBack,
                    _host.Exit, style));
                break;
            default:
                if (state.Stage == NativeNumberDrillStage.Setup)
                    items.Add(Setup(state, style));
                else if (state.Stage == NativeNumberDrillStage.Summary && state.Summary is { } summary)
                    items.Add(Summary(summary, style));
                else if (state.Item is { } item)
                    items.AddRange(Session(state, item, style));
                break;
        }
        // Source: the padded column capped at 640 and centred (Features/Activities/NumberDrillScreen.cs:105).
        var scroll = ActivityParts.Page(NativeNumberDrillAccess.Screen, "native.numberdrill.content",
            Text(NativeNumberDrillText.Title), items, style, maxWidth: 640, clearFocus: ClearFocus);
        var footer = state.Stage == NativeNumberDrillStage.InSession && state.Item is not null
            && state.Phase is NativePhase.Ready or NativePhase.Feedback;
        // Source VStack(scroll, footer): the footer stays under the scroll. The root is the same
        // BottomInset on every path.
        return new AppBottomInset("native.numberdrill.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = footer ? [scroll, Footer(state, style)] : [scroll],
        };
    }

    // ============ SETUP CARD ============
    private Surface Setup(NativeNumberDrillState state, AppStyle style)
    {
        var rows = new List<Element>
        {
            style.Text("native.numberdrill.setup.title", Text(NativeNumberDrillText.ChooseDrill),
                TextRole.Title3, heading: true),
            Label("native.numberdrill.context.label", Text(NativeNumberDrillText.Context), style),
        };
        var contexts = new List<Element>();
        foreach (var context in state.Contexts.IsDefault ? [] : state.Contexts)
        {
            var code = context.Code;
            contexts.Add(Chip(style, ContextSymbol(code), context.DisplayName, state.SelectedContext == code,
                !state.IsBusy, () => Fire(token => _presenter.SelectContextAsync(code, token)),
                $"{NativeNumberDrillAccess.Context}.{code}"));
        }
        contexts.Add(Chip(style, "asterisk", Text(NativeNumberDrillText.AnyContext), state.SelectedContext is null,
            !state.IsBusy, () => Fire(token => _presenter.SelectContextAsync(null, token)),
            NativeNumberDrillAccess.ContextAny));
        // Source Views.ButtonGroup(wraps: true): the chips touch, with no gap between them or their rows.
        rows.Add(AppFlowLayout.Make(NativeNumberDrillAccess.Context, 0, 0, [.. contexts]));

        rows.Add(Label("native.numberdrill.mode.label", Text(NativeNumberDrillText.Mode), style));
        var modes = (state.SubModes.IsDefault ? [] : state.SubModes).Select(mode =>
        {
            var code = mode.Code;
            return (Element)Chip(style, string.Empty, mode.DisplayName, state.SelectedSubMode == code, !state.IsBusy,
                () => Fire(token => _presenter.SelectSubModeAsync(code, token)),
                $"{NativeNumberDrillAccess.Mode}.{code}");
        }).ToArray();
        if (modes.Length > 0)
            rows.Add(AppFlowLayout.Make(NativeNumberDrillAccess.Mode, 0, 0, modes));

        var count = string.Format(CultureInfo.CurrentCulture, Text(NativeNumberDrillText.Items), state.ItemCount);
        rows.Add(Label(NativeNumberDrillAccess.ItemCount, count, style));
        // The source has no stepper control: minus and plus outline buttons around the count.
        rows.Add(new Surface("native.numberdrill.items.stepper")
        {
            Axis = "horizontal",
            Spacing = LayoutMetrics.ItemGap,
            Alignment = "center",
            Children =
            [
                style.Button(NativeNumberDrillAccess.ItemsDecrease, string.Empty,
                    () => Fire(token => _presenter.ChangeItemCountAsync(-1, token)), AppButtonRole.Outline,
                    !state.IsBusy && state.ItemCount > NativeNumberDrillPresenter.MinItems, symbol: "minus",
                    accessibilityText: Text(NativeNumberDrillText.FewerItems), imageScale: AppStyle.SourceImageScale),
                style.Text("native.numberdrill.items.value", state.ItemCount.ToString(CultureInfo.CurrentCulture),
                    TextRole.Body1),
                style.Button(NativeNumberDrillAccess.ItemsIncrease, string.Empty,
                    () => Fire(token => _presenter.ChangeItemCountAsync(+1, token)), AppButtonRole.Outline,
                    !state.IsBusy && state.ItemCount < NativeNumberDrillPresenter.MaxItems, symbol: "plus",
                    accessibilityText: Text(NativeNumberDrillText.MoreItems), imageScale: AppStyle.SourceImageScale),
            ],
        });
        rows.Add(new Toggle(NativeNumberDrillAccess.DueOnly)
        {
            Title = Text(NativeNumberDrillText.DueOnly),
            IsOn = state.DueOnly,
            IsEnabled = !state.IsBusy,
            Changed = value => Fire(token => _presenter.SetDueOnlyAsync(value, token)),
        }.Font(RoleFont(TextRole.Body2, style)));
        rows.Add(style.Button(NativeNumberDrillAccess.Start, Text(NativeNumberDrillText.StartSession),
            () => Fire(_presenter.StartAsync), enabled: !state.IsBusy && !string.IsNullOrEmpty(state.SelectedSubMode),
            fullWidth: true, customAvailability: true));
        if (state.ErrorKey is { } error)
            rows.Add(IconAlert(NativeNumberDrillAccess.Error, "exclamationmark.triangle", Text(error),
                NativeMessageKind.Error, style));
        return style.Card(NativeNumberDrillAccess.Setup, [.. rows], spacing: LayoutMetrics.PageGap,
            padding: LayoutMetrics.LargeCardInset);
    }

    // ============ ITEM CARD ============
    private IEnumerable<Element> Session(NativeNumberDrillState state, NativeNumberDrillItem item, AppStyle style)
    {
        var key = $"{state.ItemIndex}:{item.DisplayPrompt}:{item.PromptA}";
        if (_itemKey != key)
        {
            _itemKey = key;
            _hintsOpen = false;
        }
        var system = SystemColor(item.System);
        yield return new Surface("native.numberdrill.header")
        {
            Axis = "horizontal",
            FlexibleWidth = true,
            Alignment = "center",
            Children =
            [
                new Surface(NativeNumberDrillAccess.System)
                {
                    PaddingTop = 4,
                    PaddingBottom = 4,
                    PaddingLeading = 12,
                    PaddingTrailing = 12,
                    CornerRadius = 999,
                    FillLight = system.Light,
                    FillDark = system.Dark,
                    Children = [style.Text(NativeNumberDrillAccess.System + ".text", item.System,
                        TextRole.SmallStrong, color: new ColorPair("#FFFFFF", "#FFFFFF"))],
                },
                new Surface("native.numberdrill.header.spacer") { FlexibleWidth = true },
                new Surface(NativeNumberDrillAccess.ItemContext)
                {
                    Axis = "horizontal",
                    Spacing = 4,
                    Children =
                    [
                        AppStyle.Glyph(NativeNumberDrillAccess.ItemContext + ".icon", ContextSymbol(item.ContextCode),
                            AppColors.Text, imageScale: AppStyle.SourceImageScale),
                        style.Text(NativeNumberDrillAccess.ItemContext + ".text", item.ContextCode,
                            TextRole.Small, AppTextTone.Secondary),
                    ],
                },
            ],
        };

        if (state.ErrorKey is { } error)
            yield return style.Alert(NativeNumberDrillAccess.Error, Text(error), NativeMessageKind.Error, compact: true);
        if (state.NoticeKey is { } notice)
        {
            var message = NativeNumberDrillMessages.Notice(notice);
            yield return style.Alert(NativeNumberDrillAccess.Notice, message.Format(Text), message.Kind, compact: true);
        }

        if (state.Phase == NativePhase.Feedback && state.Feedback is { } feedback)
        {
            if (item.SubModeCode == NativeNumberSubMode.Disambiguate)
            {
                yield return Paired(state, item, true, style);
                yield return Paired(state, item, false, style);
            }
            foreach (var element in Feedback(state, feedback, style))
                yield return element;
            yield break;
        }

        switch (item.SubModeCode)
        {
            case NativeNumberSubMode.ListenAndType:
                yield return AppStyle.CenteredRow("native.numberdrill.play.frame",
                    PlayButton(state, style, NativeNumberDrillText.Play));
                break;
            case NativeNumberSubMode.ReadAndProduce:
                yield return AppStyle.CenteredRow("native.numberdrill.prompt.frame",
                    style.Text(NativeNumberDrillAccess.Prompt, item.DisplayPrompt, TextRole.Display,
                        AppTextTone.Primary));
                break;
            case NativeNumberSubMode.TapTheCounter:
                if (!string.IsNullOrEmpty(item.NounCue))
                    yield return AppStyle.CenteredRow("native.numberdrill.nouncue.frame", new Surface(
                        NativeNumberDrillAccess.NounCue)
                    {
                        Axis = "horizontal",
                        Spacing = 4,
                        Children =
                        [
                            AppStyle.Glyph(NativeNumberDrillAccess.NounCue + ".icon", "tag", AppColors.Text, imageScale: AppStyle.SourceImageScale),
                            style.Text(NativeNumberDrillAccess.NounCue + ".text", item.NounCue, TextRole.Body2,
                                AppTextTone.Secondary),
                        ],
                    });
                yield return AppStyle.CenteredRow("native.numberdrill.prompt.frame",
                    style.Text(NativeNumberDrillAccess.Prompt, item.DisplayPrompt, TextRole.Display));
                if (!item.Choices.IsDefaultOrEmpty)
                    yield return ChoiceGroup(state, item, style);
                break;
            case NativeNumberSubMode.ListenAndPlace:
                yield return AppStyle.CenteredRow("native.numberdrill.play.frame",
                    PlayButton(state, style, NativeNumberDrillText.PlayAudio));
                yield return AppStyle.CenteredRow("native.numberdrill.instructions.frame",
                    style.Text("native.numberdrill.instructions", Text(NativeNumberDrillText.ListenAndPlaceInstructions),
                        TextRole.Body1, AppTextTone.Secondary));
                if (!item.Choices.IsDefaultOrEmpty)
                    yield return ChoiceGroup(state, item, style);
                yield return AppStyle.CenteredRow("native.numberdrill.replay.frame",
                    style.Button(NativeNumberDrillAccess.Replay, Text(NativeNumberDrillText.Replay),
                        () => Fire(_presenter.PlayAudioAsync), AppButtonRole.Outline,
                        !state.IsBusy && !state.IsPlayingAudio, symbol: "arrow.clockwise"));
                break;
            case NativeNumberSubMode.Disambiguate:
                yield return Paired(state, item, true, style);
                yield return Paired(state, item, false, style);
                yield return style.Button(NativeNumberDrillAccess.SubmitBoth, Text(NativeNumberDrillText.SubmitBoth),
                    () => Fire(_presenter.SubmitBothAsync), enabled: state.CanSubmitBoth, fullWidth: true,
                    customAvailability: true);
                break;
        }

        if (!NativeNumberSubMode.IsTextEntry(item.SubModeCode))
            yield break;

        if (!item.Hints.IsDefaultOrEmpty)
        {
            yield return new ActionButton(NativeNumberDrillAccess.HintToggle)
            {
                Style = "plain",
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                AccessibilityText = Text(NativeNumberDrillText.ShowHint),
                AccessibilitySelected = _hintsOpen,
                Action = () =>
                {
                    _hintsOpen = !_hintsOpen;
                    _host.Publish();
                },
                Children =
                [
                    new Surface(NativeNumberDrillAccess.HintToggle + ".row")
                    {
                        Axis = "horizontal",
                        Spacing = 4,
                        Alignment = "center",
                        Children =
                        [
                            AppStyle.Glyph(NativeNumberDrillAccess.HintToggle + ".chevron",
                                _hintsOpen ? "chevron.down" : "chevron.right", AppColors.Text, imageScale: AppStyle.SourceImageScale),
                            AppStyle.Glyph(NativeNumberDrillAccess.HintToggle + ".icon", "lightbulb", AppColors.Text, imageScale: AppStyle.SourceImageScale),
                            style.Text(NativeNumberDrillAccess.HintToggle + ".text", Text(NativeNumberDrillText.ShowHint),
                                TextRole.Body2, AppTextTone.Secondary),
                        ],
                    },
                ],
            };
            if (_hintsOpen)
                yield return new Surface(NativeNumberDrillAccess.Hints)
                {
                    Spacing = 4,
                    PaddingLeading = 16,
                    Alignment = "leading",
                    Children = [.. item.Hints.Select((hint, index) => style.Text(
                        $"{NativeNumberDrillAccess.Hints}.{index}", $"• {hint}", TextRole.Body2,
                        AppTextTone.Secondary))],
                };
        }

        // No focus request: the released app shows a new item with no keyboard (measured on items 1 and 2);
        // the field takes focus only when the user taps it.
        var placeholder = string.Format(CultureInfo.CurrentCulture, Text(NativeNumberDrillText.ExamplePattern),
            item.SpacingHint);
        var field = ActivityParts.Field(NativeNumberDrillAccess.Answer, placeholder, state.Answer, value =>
        {
            // No publish on each key: a re-render would interrupt Korean IME composition.
            var could = _state.CanSubmitText;
            _state = _presenter.UpdateAnswer(value);
            if (_state.CanSubmitText != could)
                _host.Publish();
        }, SubmitText, !state.IsBusy, _inputFocused, ChangeFocus, KoreanSpeech);
        yield return style.InputBox("native.numberdrill.answer.box", field);
        yield return style.Button(NativeNumberDrillAccess.Submit, Text(NativeNumberDrillText.Submit), SubmitText,
            enabled: state.CanSubmitText, fullWidth: true, customAvailability: true);
    }

    private void SubmitText()
    {
        _inputFocused = false;
        Fire(token => _presenter.SubmitAnswerAsync(null, token));
    }

    private ActionButton PlayButton(NativeNumberDrillState state, AppStyle style, string idleKey)
    {
        var playing = state.IsPlayingAudio;
        // Source btn-lg btn-ss-primary: the primary fill with 10/24 label padding.
        return style.Button(NativeNumberDrillAccess.Play, Text(playing ? NativeNumberDrillText.Playing : idleKey),
            () => Fire(_presenter.PlayAudioAsync), AppButtonRole.Primary,
            !playing && !state.IsBusy && state.Item?.HasAudio == true,
            symbol: playing ? "speaker.slash" : "speaker.wave.2", horizontalPadding: 24, verticalPadding: 10);
    }

    private Surface ChoiceGroup(NativeNumberDrillState state, NativeNumberDrillItem item, AppStyle style) =>
        AppStyle.CenteredRow("native.numberdrill.choices.frame", AppFlowLayout.Make("native.numberdrill.choices", 8, 8, [.. item.Choices.Select((choice, index) => (Element)style.Button(
                $"{NativeNumberDrillAccess.Choice}.{index}", choice,
                () => Fire(token => _presenter.TapChoiceAsync(choice, token)), AppButtonRole.Outline,
                !state.IsBusy, accessibilityText: choice, horizontalPadding: 20, textRole: TextRole.Title2,
                verticalPadding: 12, minHeight: 64))]));

    private Surface Paired(NativeNumberDrillState state, NativeNumberDrillItem item, bool a, AppStyle style)
    {
        var feedback = state.Phase == NativePhase.Feedback ? state.Feedback : null;
        var prompt = a ? item.PromptA : item.PromptB;
        var choices = a ? item.ChoicesA : item.ChoicesB;
        var selected = a ? state.SelectedAnswerA : state.SelectedAnswerB;
        var side = a ? "a" : "b";
        var rows = new List<Element>
        {
            style.Text($"native.numberdrill.paired.{side}.label",
                Text(a ? NativeNumberDrillText.PromptA : NativeNumberDrillText.PromptB), TextRole.Body2,
                AppTextTone.Secondary),
            style.Text(a ? NativeNumberDrillAccess.PromptA : NativeNumberDrillAccess.PromptB, prompt ?? string.Empty,
                TextRole.Title3),
        };
        if (!choices.IsDefaultOrEmpty)
            rows.Add(AppFlowLayout.Make($"native.numberdrill.paired.{side}.choices", 8, 8, [.. choices.Select((choice, index) => (Element)Chip(style, string.Empty, choice,
                    selected == choice, feedback is null && !state.IsBusy,
                    () => Fire(token => _presenter.SelectPairedAnswerAsync(a, choice, token)),
                    $"{(a ? NativeNumberDrillAccess.ChoiceA : NativeNumberDrillAccess.ChoiceB)}.{index}"))]));
        var hint = a ? item.HintA : item.HintB;
        if (feedback is not null && !string.IsNullOrEmpty(hint))
            rows.Add(IconAlert(a ? NativeNumberDrillAccess.HintA : NativeNumberDrillAccess.HintB, "info.circle", hint,
                NativeMessageKind.Info, style));
        var correct = a ? feedback?.CorrectA : feedback?.CorrectB;
        var border = correct is null ? style.Appearance.Border
            : correct.Value ? style.Appearance.Success : style.Appearance.Wrong;
        var surface = style.Appearance.CardSurface;
        return new Surface($"native.numberdrill.paired.{side}")
        {
            Spacing = LayoutMetrics.ItemGap,
            FlexibleWidth = true,
            Alignment = "leading",
            PaddingTop = LayoutMetrics.CardInset,
            PaddingBottom = LayoutMetrics.CardInset,
            PaddingLeading = LayoutMetrics.CardInset,
            PaddingTrailing = LayoutMetrics.CardInset,
            CornerRadius = 12,
            FillLight = surface.Light,
            FillDark = surface.Dark,
            BorderLight = border.Light,
            BorderDark = border.Dark,
            BorderWidth = correct is null ? 1 : 2,
            Children = [.. rows],
        };
    }

    private IEnumerable<Element> Feedback(NativeNumberDrillState state, NativeNumberDrillFeedback feedback,
        AppStyle style)
    {
        var colors = style.AnswerColors(feedback.IsCorrect);
        var ink = colors.Text;
        var verdict = feedback.VerdictKey is { } key ? Text(key) : feedback.Verdict ?? string.Empty;
        var rows = new List<Element>
        {
            new Surface(NativeNumberDrillAccess.Verdict)
            {
                Axis = "horizontal",
                Spacing = 8,
                Alignment = "center",
                Children =
                [
                    new AppSymbol(NativeNumberDrillAccess.Verdict + ".icon")
                    {
                        Name = feedback.IsCorrect ? "checkmark.circle.fill" : "xmark.circle.fill",
                        ColorLight = ink.Light,
                        ColorDark = ink.Dark,
                        ImageScale = AppStyle.SourceImageScale,
                    },
                    style.Text(NativeNumberDrillAccess.Verdict + ".text", verdict, TextRole.Title3),
                ],
            },
        };
        if (!string.IsNullOrEmpty(feedback.UserAnswer))
            rows.Add(LabeledLine(NativeNumberDrillAccess.YouTyped, Text(NativeNumberDrillText.YouTyped),
                feedback.UserAnswer, style));
        if (!string.IsNullOrEmpty(feedback.DigitDisplay))
            rows.Add(LabeledLine(NativeNumberDrillAccess.DigitAnswer, Text(NativeNumberDrillText.Number),
                feedback.DigitDisplay, style));
        rows.Add(LabeledLine(NativeNumberDrillAccess.KoreanAnswer, Text(NativeNumberDrillText.Korean),
            feedback.CanonicalAnswer, style));
        if (!feedback.IsCorrect && !string.IsNullOrEmpty(feedback.ErrorClass))
        {
            var tip = feedback.TipKey is { } tipKey ? Text(tipKey) : feedback.Tip ?? string.Empty;
            rows.Add(new Surface(NativeNumberDrillAccess.ErrorClass + ".row")
            {
                Axis = "horizontal",
                Spacing = 8,
                Alignment = "top",
                Children =
                [
                    new AppSymbol(NativeNumberDrillAccess.ErrorClass + ".icon")
                    {
                        Name = "info.circle",
                        ColorLight = ink.Light,
                        ColorDark = ink.Dark,
                        ImageScale = AppStyle.SourceImageScale,
                    },
                    LabeledLine(NativeNumberDrillAccess.ErrorClass, $"{feedback.ErrorClass}:", tip, style),
                ],
            });
        }
        if (feedback.ProgressTotal is int total && feedback.NextReviewUtc is { } due)
            rows.Add(new Surface(NativeNumberDrillAccess.MasteryProgress)
            {
                Opacity = 0.75,
                Children = [style.Text(NativeNumberDrillAccess.MasteryProgress + ".text", string.Format(
                    CultureInfo.CurrentCulture, Text(NativeNumberDrillText.MasteryProgress), feedback.ProgressCorrect ?? 0,
                    total, due.ToLocalTime().ToString("MMM d", CultureInfo.CurrentCulture)), TextRole.Small)],
            });
        yield return style.AlertPanel(NativeNumberDrillAccess.Feedback, [.. rows], colors);

        if (!feedback.IsCorrect)
        {
            // Source SuccessOutlineSmallButton: the success border and ink, 4-point label padding.
            var success = style.Appearance.Success;
            var horizontal = style.Appearance.BootstrapSmallButtonHorizontalPadding(style.ViewportWidth);
            // Source SourceButton: the label in the Button role, scaled by the app text size.
            var metrics = Typography.For(TextRole.Button, style.ViewportWidth, 1,
                style.Appearance.Selection.ThemeId);
            yield return AppStyle.CenteredRow("native.numberdrill.override.frame", new ActionButton(
                NativeNumberDrillAccess.Override)
            {
                Title = Text(NativeNumberDrillText.IWasCorrect),
                Symbol = "checkmark",
                // Source overrideLabel.Spacing = 4 (NumberDrillScreen.cs:457).
                IconSpacing = 4,
                // SuccessOutlineSmallButton does not resize its glyph, so the old shim draws it large.
                ImageScale = AppStyle.SourceImageScale,
                Style = "bootstrap",
                IsEnabled = !state.IsOverriding,
                Action = () => Fire(_presenter.OverrideAsync),
                MinHeight = LayoutMetrics.MinimumTouchHeight,
                PaddingTop = 4,
                PaddingBottom = 4,
                PaddingLeading = horizontal,
                PaddingTrailing = horizontal,
                CornerRadius = style.Appearance.BootstrapRadius,
                FillLight = "#00000000",
                FillDark = "#00000000",
                BorderLight = success.Light,
                BorderDark = success.Dark,
                BorderWidth = style.Appearance.BootstrapBaseButtonBorderWidth,
                ForegroundLight = success.Light,
                ForegroundDark = success.Dark,
                DisabledOpacity = 0.65,
                FontSize = metrics.Size * style.TextScale,
                FontWeight = style.Appearance.FontWeight(metrics.Weight),
                FontName = style.Appearance.FontPostScriptName(metrics.Weight) ?? string.Empty,
                LineHeight = metrics.LineHeight,
            });
        }

        yield return style.Button(NativeNumberDrillAccess.Next,
            Text(state.IsLastItem ? NativeNumberDrillText.Finish : NativeNumberDrillText.Next),
            () => Fire(_presenter.NextAsync), fullWidth: true);
    }

    // Source style.Text gives both parts the default ink, also inside the alert panel.
    private static Surface LabeledLine(string id, string label, string value, AppStyle style) =>
        new(id)
        {
            Axis = "horizontal",
            Spacing = 4,
            AccessibilityText = $"{label} {value}",
            Children =
            [
                style.Text(id + ".label", label, TextRole.Body2Strong),
                style.Text(id + ".value", value, TextRole.Body2),
            ],
        };

    private static Surface IconAlert(string id, string symbol, string message, NativeMessageKind kind, AppStyle style)
    {
        var ink = style.AlertColors(kind).Text;
        return style.AlertPanel(id,
        [
            new Surface(id + ".row")
            {
                Axis = "horizontal",
                Spacing = 8,
                Alignment = "center",
                Children =
                [
                    new AppSymbol(id + ".icon") { Name = symbol, ColorLight = ink.Light, ColorDark = ink.Dark, ImageScale = AppStyle.SourceImageScale },
                    // Source style.Text: the default ink; only the glyph takes the alert ink.
                    style.Text(id + ".text", message, TextRole.Body2),
                ],
            },
        ], kind, compact: true);
    }

    private static Surface Footer(NativeNumberDrillState state, AppStyle style)
    {
        var correct = string.Format(CultureInfo.CurrentCulture, Text(NativeNumberDrillText.CorrectCount),
            state.CorrectCount);
        var success = style.Appearance.Success;
        var onSuccess = style.Appearance.OnSuccess;
        var gutter = LayoutMetrics.PageGutter(style.ViewportWidth);
        return new Surface("native.numberdrill.footer")
        {
            Axis = "horizontal",
            FlexibleWidth = true,
            Alignment = "center",
            PaddingTop = 12,
            PaddingBottom = 12,
            PaddingLeading = gutter,
            PaddingTrailing = gutter,
            FillLight = AppColors.Card.Light,
            FillDark = AppColors.Card.Dark,
            Children =
            [
                style.Text(NativeNumberDrillAccess.Progress, $"{state.ItemIndex + 1} / {state.ItemTotal}",
                    TextRole.Body1, AppTextTone.Secondary),
                new Surface("native.numberdrill.footer.spacer") { FlexibleWidth = true },
                new Surface(NativeNumberDrillAccess.CorrectCount)
                {
                    Axis = "horizontal",
                    Spacing = 4,
                    Alignment = "center",
                    PaddingTop = 4,
                    PaddingBottom = 4,
                    PaddingLeading = 12,
                    PaddingTrailing = 12,
                    CornerRadius = 999,
                    FillLight = success.Light,
                    FillDark = success.Dark,
                    AccessibilityText = correct,
                    Children =
                    [
                        new AppSymbol(NativeNumberDrillAccess.CorrectCount + ".icon")
                        {
                            Name = "checkmark",
                            ColorLight = onSuccess.Light,
                            ColorDark = onSuccess.Dark,
                            ImageScale = AppStyle.SourceImageScale,
                        },
                        style.Text(NativeNumberDrillAccess.CorrectCount + ".text", correct, TextRole.SmallStrong,
                            color: onSuccess),
                    ],
                },
            ],
        };
    }

    // ============ SUMMARY SCREEN ============
    private Surface Summary(NativeNumberDrillSummary summary, AppStyle style)
    {
        var appearance = style.Appearance;
        var rows = new List<Element>
        {
            // Source summary: the title row and the stats row are leading in the card.
            new Surface("native.numberdrill.summary.title")
            {
                Axis = "horizontal",
                Spacing = 8,
                Alignment = "center",
                Children =
                [
                    AppStyle.Glyph("native.numberdrill.summary.title.icon", "checkmark.circle", AppColors.Success,
                        imageScale: AppStyle.SourceImageScale),
                    style.Text("native.numberdrill.summary.title.text", Text(NativeNumberDrillText.SessionComplete),
                        TextRole.Title1, heading: true),
                ],
            },
            new Surface("native.numberdrill.summary.stats")
            {
                Axis = "horizontal",
                Spacing = 32,
                Children =
                [
                    Stat(NativeNumberDrillAccess.SummaryCorrect, $"{summary.CorrectCount}/{summary.TotalItems}",
                        Text(NativeNumberDrillText.Correct), appearance.Success, style),
                    Stat(NativeNumberDrillAccess.SummaryMedian,
                        string.Format(CultureInfo.CurrentCulture, Text(NativeNumberDrillText.Milliseconds),
                            summary.MedianLatencyMs),
                        Text(NativeNumberDrillText.MedianTime), appearance.Text, style),
                ],
            },
        };
        if (!summary.ErrorClassBreakdown.IsDefaultOrEmpty)
        {
            var patterns = new List<Element>
            {
                style.Text("native.numberdrill.summary.patterns.title", Text(NativeNumberDrillText.PatternsToReview),
                    TextRole.Title3, heading: true),
            };
            var warning = appearance.Warning;
            var index = 0;
            foreach (var (error, count) in summary.ErrorClassBreakdown)
            {
                var id = $"{NativeNumberDrillAccess.Patterns}.{index++}";
                patterns.Add(new Surface(id)
                {
                    Axis = "horizontal",
                    FlexibleWidth = true,
                    Alignment = "center",
                    AccessibilityText = $"{error} {count}",
                    Children =
                    [
                        style.Text(id + ".error", error, TextRole.Body2),
                        new Surface(id + ".spacer") { FlexibleWidth = true },
                        new Surface(id + ".badge")
                        {
                            PaddingTop = 2,
                            PaddingBottom = 2,
                            PaddingLeading = 8,
                            PaddingTrailing = 8,
                            CornerRadius = 6,
                            FillLight = warning.Light,
                            FillDark = warning.Dark,
                            Children = [style.Text(id + ".count", count.ToString(CultureInfo.CurrentCulture),
                                TextRole.SmallStrong, color: new ColorPair("#212529", "#212529"))],
                        },
                    ],
                });
            }
            rows.Add(new Surface(NativeNumberDrillAccess.Patterns)
            {
                Spacing = 6,
                FlexibleWidth = true,
                Alignment = "leading",
                Children = [.. patterns],
            });
        }
        // Source WithStackingWhenTooWide (issue 462): side by side where both fit, else stacked,
        // centred in the card.
        rows.Add(AppStyle.CenteredRow("native.numberdrill.summary.actions.frame", new AppFitStack(
            "native.numberdrill.summary.actions")
        {
            Spacing = LayoutMetrics.ItemGap,
            Children =
            [
                style.Button(NativeNumberDrillAccess.AnotherRound, Text(NativeNumberDrillText.AnotherRound),
                    () => Fire(_presenter.TryAgainAsync)),
                style.Button(NativeNumberDrillAccess.Done, Text(NativeNumberDrillText.Done), _host.Exit,
                    AppButtonRole.Secondary),
            ],
        }));
        var card = style.Card(NativeNumberDrillAccess.Summary, [.. rows], spacing: LayoutMetrics.PageGap,
            padding: LayoutMetrics.LargeCardInset);
        return card;
    }

    private static ActionButton Chip(AppStyle style, string symbol, string title, bool selected, bool enabled,
        Action action, string id) =>
        // Source: an outline chip, drawn with the primary fill and on-primary ink when selected; an icon
        // sits 4 points from its title (NumberDrillScreen.cs:583).
        style.Button(id, title, action, selected ? AppButtonRole.Primary : AppButtonRole.Outline, enabled,
            symbol: symbol, accessibilityText: title, selected: selected, iconSpacing: 4);

    // Source Stat: a VStack (default leading here, default spacing) of the Title2 value and Small label.
    private static Surface Stat(string id, string value, string label, ColorPair color, AppStyle style) =>
        new(id)
        {
            Spacing = 8,
            Alignment = "leading",
            AccessibilityText = $"{label} {value}",
            Children =
            [
                style.Text(id + ".value", value, TextRole.Title2, color: color),
                style.Text(id + ".label", label, TextRole.Small, AppTextTone.Secondary),
            ],
        };

    // Source style.Text(toggle, Body2): the role's face and size at the app and system text size.
    private static Font RoleFont(TextRole role, AppStyle style)
    {
        var metrics = Typography.For(role, style.ViewportWidth, 1, style.Appearance.Selection.ThemeId);
        return AppFont.Face(style.Appearance.FontPostScriptName(metrics.Weight) ?? string.Empty,
            metrics.Size * style.TextScale, style.Appearance.FontWeight(metrics.Weight));
    }

    private static StyledText Label(string id, string title, AppStyle style) =>
        style.Text(id, title, TextRole.Body2Strong);

    /// <summary>Source context icons (bi-cup, bi-clock, bi-cake, bi-currency-dollar, bi-calendar, bi-trophy, bi-123).</summary>
    internal static string ContextSymbol(string code) => code switch
    {
        "Counting" => "cup.and.saucer",
        "Time" => "clock",
        "Age" => "birthday.cake",
        "Money" => "dollarsign.circle",
        "Date" => "calendar",
        "Ordinal" => "trophy",
        _ => "number",
    };

    /// <summary>Source chip-system-*: Sino teal, Native and Mixed purple (no gradient fill), white text.</summary>
    internal static ColorPair SystemColor(string system) => system switch
    {
        "Sino" => new("#20C997", "#20C997"),
        _ => new("#6F42C1", "#6F42C1"),
    };

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
