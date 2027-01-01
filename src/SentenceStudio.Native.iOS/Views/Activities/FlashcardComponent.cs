using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

// The Flashcard Preview page (source FlashcardScreen): "Card i / n" with the tallies, the card
// that flips on a tap, the Incorrect / Correct answer buttons, and the summary.
internal sealed class FlashcardComponent : Component, IActivityPage
{
    private readonly ActivityHost _host;
    private readonly ActivityWait _wait;
    private readonly NativeFlashcardPresenter _presenter;
    private NativeFlashcardState _state = new(NativePhase.Loading);

    internal FlashcardComponent(ActivityHost host)
    {
        _host = host;
        _wait = new(host.Publish);
        _presenter = host.Services.GetRequiredService<NativeFlashcardPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeFlashcardText.Title;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeFlashcardState state)
    {
        _state = state;
        _host.Publish();
    }

    // Card actions bypass the controller's busy gate so the 160 ms answer delay never disables Back.
    private void Fire(Func<CancellationToken, Task<NativeFlashcardState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeFlashcardState>> action)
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
            // Source FlashcardScreen logs the failure and keeps the card (the presenter state is unchanged).
            _host.Logger?.LogError(ex, "Next Flashcard Preview action failed.");
        }
        _host.Publish();
    }

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var items = new List<Element>();
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                var wide = ActivityWait.PageWidth(style, 560 + 2 * LayoutMetrics.PageGutter(style.ViewportWidth));
                items.Add(_wait.Said(NativeFlashcardAccess.Loading, Text(NativeFlashcardText.Loading), style));
                items.Add(_wait.Block(NativeFlashcardAccess.Loading + ".card", wide, 280));
                items.Add(_wait.Row(NativeFlashcardAccess.Loading + ".answers", 2, LayoutMetrics.MinimumTouchHeight, wide, style.Appearance.ButtonRadius, LayoutMetrics.ItemGap));
                break;
            case NativePhase.Summary:
                items.Add(Summary(state, style));
                break;
            case NativePhase.Ready when state.Current is { } card:
                items.Add(Header(state, style));
                items.Add(Card(card, state, style));
                items.Add(Answers(state, style));
                break;
            default:
                var empty = state.Phase == NativePhase.Empty;
                items.AddRange(ActivityParts.EmptyOrError(empty,
                    empty ? NativeFlashcardAccess.Empty : NativeFlashcardAccess.Error,
                    Text(state.ErrorKey ?? NativeFlashcardText.NoVocabulary), NativeFlashcardAccess.EmptyBack,
                    _host.Exit, style));
                break;
        }
        // Source: the column capped at 560 and centred, then padded (Features/Activities/FlashcardScreen.cs:183).
        // Page puts the padding inside the cap, so the cap adds the two gutters.
        var gutter = LayoutMetrics.PageGutter(style.ViewportWidth);
        return ActivityParts.Page(NativeFlashcardAccess.Screen, "native.flashcards.content",
            Text(NativeFlashcardText.Title), items, style,
            centered: state.Phase is not (NativePhase.Ready or NativePhase.Loading or NativePhase.Idle),
            maxWidth: 560 + 2 * gutter);
    }

    private static Surface Header(NativeFlashcardState state, AppStyle style)
    {
        var correct = $"{state.CorrectCount.ToString(CultureInfo.CurrentCulture)} {Text(NativeFlashcardText.Correct)}";
        var incorrect =
            $"{state.IncorrectCount.ToString(CultureInfo.CurrentCulture)} {Text(NativeFlashcardText.Incorrect)}";
        return new Surface("native.flashcards.header")
        {
            Axis = "horizontal",
            Spacing = LayoutMetrics.ItemGap,
            FlexibleWidth = true,
            Alignment = "center",
            Children =
            [
                new Surface(NativeFlashcardAccess.Counter + ".frame")
                {
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    Children =
                    [
                        style.Text(NativeFlashcardAccess.Counter, string.Format(CultureInfo.CurrentCulture,
                            Text(NativeFlashcardText.CardCounter), state.CurrentIndex + 1, state.Total),
                            TextRole.Body2, AppTextTone.Secondary),
                    ],
                },
                new Surface("native.flashcards.tallies")
                {
                    Axis = "horizontal",
                    Spacing = 4,
                    Children =
                    [
                        style.Text(NativeFlashcardAccess.CorrectTally, correct, TextRole.Body2,
                            AppTextTone.Success),
                        style.Text("native.flashcards.tallies.separator", "·", TextRole.Body2,
                            AppTextTone.Secondary),
                        style.Text(NativeFlashcardAccess.IncorrectTally, incorrect, TextRole.Body2,
                            AppTextTone.Wrong),
                    ],
                },
            ],
        };
    }

    private ActionButton Card(NativeFlashcard card, NativeFlashcardState state, AppStyle style)
    {
        var term = state.IsFlipped ? card.NativeTerm : card.TargetTerm;
        var speech = state.IsFlipped ? string.Empty : NativeFlashcardText.TargetSpeechLanguage;
        // Waits for Next runtime: a horizontal drag gesture with a live offset and rotation, and an
        // animated throw off screen, on the card (Features/Activities/FlashcardScreen.cs:101-143, 236-241).
        // A swipe cannot answer here; a tap flips, and the Incorrect / Correct buttons answer. During
        // the 160 ms answer delay the card is dimmed and disabled in place of the throw.
        return new ActionButton(NativeFlashcardAccess.Card)
        {
            Style = "plain",
            IsEnabled = !state.IsAnimating,
            FlexibleWidth = true,
            AccessibilityText = term,
            SpeechLanguage = speech,
            Opacity = state.IsAnimating ? 0.4 : 1,
            DisabledOpacity = 1,
            Action = () => Fire(_presenter.FlipAsync),
            Children =
            [
                new Surface(NativeFlashcardAccess.Card + ".surface")
                {
                    FlexibleWidth = true,
                    Alignment = "center",
                    FrameAlignment = "center",
                    MinHeight = 280,
                    PaddingTop = 24,
                    PaddingBottom = 24,
                    PaddingLeading = 24,
                    PaddingTrailing = 24,
                    CornerRadius = 16,
                    FillLight = AppColors.Card.Light,
                    FillDark = AppColors.Card.Dark,
                    Children =
                    [
                        style.Text(NativeFlashcardAccess.Card + ".term", term, TextRole.Display,
                            AppTextTone.Primary, speechLanguage: speech),
                    ],
                },
            ],
        };
    }

    private Surface Answers(NativeFlashcardState state, AppStyle style)
    {
        var appearance = style.Appearance;
        return new Surface("native.flashcards.answers")
        {
            Axis = "horizontal",
            Spacing = LayoutMetrics.ItemGap,
            FlexibleWidth = true,
            Children =
            [
                Answer(NativeFlashcardAccess.Incorrect, "arrow.left", Text(NativeFlashcardText.Incorrect),
                    appearance.Wrong, leadingSymbol: true, !state.IsAnimating,
                    () => Fire(token => _presenter.AnswerAsync(false, token)), style),
                Answer(NativeFlashcardAccess.Correct, "arrow.right", Text(NativeFlashcardText.Correct),
                    appearance.Success, leadingSymbol: false, !state.IsAnimating,
                    () => Fire(token => _presenter.AnswerAsync(true, token)), style),
            ],
        };
    }

    /// <summary>Source style.OutlineButton with a coloured "symbol + label" (full width).</summary>
    private static ActionButton Answer(string id, string symbol, string label, ColorPair ink, bool leadingSymbol,
        bool enabled, Action action, AppStyle style)
    {
        var appearance = style.Appearance;
        var glyph = new Symbol(id + ".symbol")
        {
            Name = symbol,
            ColorLight = ink.Light,
            ColorDark = ink.Dark,
            // Source SourceUiStyle.SizeGlyphsBesideTitle: the glyph is fixed at the Button role size.
            Size = Typography.For(TextRole.Button, style.ViewportWidth,
                style.Selection.FontScale, style.Selection.ThemeId).Size,
        };
        var text = style.Text(id + ".text", label, TextRole.Button, color: ink);
        var corners = appearance.Selection.ThemeId == "sketchy" ? "255,25,25,225,225,25,25,255" : string.Empty;
        return new ActionButton(id)
        {
            Style = "bootstrap",
            IsEnabled = enabled,
            DisabledOpacity = 0.65,
            FlexibleWidth = true,
            FrameAlignment = "center",
            MinHeight = LayoutMetrics.MinimumTouchHeight,
            PaddingTop = 6,
            PaddingBottom = 6,
            PaddingLeading = ThemeAppearance.BootstrapCustomButtonHorizontalPadding(style.ViewportWidth),
            PaddingTrailing = ThemeAppearance.BootstrapCustomButtonHorizontalPadding(style.ViewportWidth),
            CornerRadius = appearance.BootstrapRadius,
            Corners = corners,
            FillLight = appearance.BootstrapOutlineSecondaryFill?.Light ?? string.Empty,
            FillDark = appearance.BootstrapOutlineSecondaryFill?.Dark ?? string.Empty,
            BorderLight = appearance.BootstrapButtonBorder.Light,
            BorderDark = appearance.BootstrapButtonBorder.Dark,
            BorderWidth = appearance.BootstrapBaseButtonBorderWidth,
            AccessibilityText = label,
            Action = action,
            Children =
            [
                new Surface(id + ".label")
                {
                    Axis = "horizontal",
                    Spacing = 4,
                    Alignment = "center",
                    Children = leadingSymbol ? [glyph, text] : [text, glyph],
                },
            ],
        };
    }

    private Surface Summary(NativeFlashcardState state, AppStyle style)
    {
        var appearance = style.Appearance;
        var results = state.Results.IsDefault ? [] : state.Results;
        var rows = new List<Element>
        {
            new Surface("native.flashcards.summary.stats")
            {
                Axis = "horizontal",
                Spacing = 32,
                FlexibleWidth = true,
                FrameAlignment = "center",
                Children =
                [
                    ActivityParts.Stat(NativeFlashcardAccess.SummaryCorrect,
                        state.CorrectCount.ToString(CultureInfo.CurrentCulture), Text(NativeFlashcardText.Correct),
                        appearance.Success, style, 0),
                    ActivityParts.Stat(NativeFlashcardAccess.SummaryIncorrect,
                        state.IncorrectCount.ToString(CultureInfo.CurrentCulture),
                        Text(NativeFlashcardText.Incorrect), appearance.Wrong, style, 0),
                    ActivityParts.Stat(NativeFlashcardAccess.SummaryTotal,
                        results.Length.ToString(CultureInfo.CurrentCulture), Text(NativeFlashcardText.Total),
                        appearance.Text, style, 0),
                ],
            },
            new Divider("native.flashcards.summary.divider"),
        };
        foreach (var result in results)
        {
            var id = $"{NativeFlashcardAccess.SummaryRow}.{result.Card.Index}";
            var mark = result.WasCorrect ? appearance.Success : appearance.Wrong;
            rows.Add(new Surface(id)
            {
                Axis = "horizontal",
                Spacing = LayoutMetrics.ItemGap,
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Alignment = "center",
                AccessibilityText = string.Format(CultureInfo.CurrentCulture, "{0}, {1}, {2}",
                    result.Card.TargetTerm, result.Card.NativeTerm,
                    Text(result.WasCorrect ? NativeFlashcardText.Correct : NativeFlashcardText.Incorrect)),
                Children =
                [
                    new AppSymbol(id + ".mark")
                    {
                        Name = result.WasCorrect ? "checkmark.circle.fill" : "xmark.circle.fill",
                        ColorLight = mark.Light,
                        ColorDark = mark.Dark,
                        ImageScale = AppStyle.SourceImageScale,
                    },
                    style.Text(id + ".target", result.Card.TargetTerm, TextRole.Body1Bold,
                        AppTextTone.Primary, speechLanguage: NativeFlashcardText.TargetSpeechLanguage),
                    style.Text(id + ".arrow", "→", TextRole.Body1, AppTextTone.Secondary),
                    style.Text(id + ".native", result.Card.NativeTerm, TextRole.Body1),
                ],
            });
        }
        return new Surface(NativeFlashcardAccess.Summary)
        {
            Spacing = LayoutMetrics.PageGap,
            FlexibleWidth = true,
            Alignment = "center",
            FrameAlignment = "center",
            Children =
            [
                ActivityParts.Heading("native.flashcards.summary.title", "checklist",
                    Text(NativeFlashcardText.Summary), style),
                // Source style.Card(list, maxWidth: 560) (Features/Activities/FlashcardScreen.cs:322).
                style.Card("native.flashcards.summary.card", [.. rows], spacing: LayoutMetrics.ItemGap,
                    maxWidth: 560),
                AppStyle.CenteredRow(NativeFlashcardAccess.Done + ".frame",
                    style.Button(NativeFlashcardAccess.Done, Text(NativeFlashcardText.Done), _host.Exit,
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
