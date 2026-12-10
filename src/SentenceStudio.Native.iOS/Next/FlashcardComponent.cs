using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// The Flashcard Preview page (source FlashcardScreen): "Card i / n" with the tallies, the card
// that flips on a tap, the Incorrect / Correct answer buttons, and the summary.
internal sealed class FlashcardComponent : Component, INextActivity
{
    private readonly NextActivityHost _host;
    private readonly NativeFlashcardPresenter _presenter;
    private NativeFlashcardState _state = new(NativePhase.Loading);

    internal FlashcardComponent(NextActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeFlashcardPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeFlashcardText.Title;

    Component INextActivity.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => NextApplicationController.Text(key);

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
                items.AddRange(NextActivityParts.Loading(NativeFlashcardAccess.Loading,
                    Text(NativeFlashcardText.Loading), style));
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
                items.AddRange(NextActivityParts.EmptyOrError(empty,
                    empty ? NativeFlashcardAccess.Empty : NativeFlashcardAccess.Error,
                    Text(state.ErrorKey ?? NativeFlashcardText.NoVocabulary), NativeFlashcardAccess.EmptyBack,
                    _host.Exit, style));
                break;
        }
        // Source: the column capped at 560 and centred, then padded (Features/Activities/FlashcardScreen.cs:183).
        // Page puts the padding inside the cap, so the cap adds the two gutters.
        var gutter = SourceUiLayout.PageGutter(style.ViewportWidth);
        return NextActivityParts.Page(NativeFlashcardAccess.Screen, "native.flashcards.content",
            Text(NativeFlashcardText.Title), items, style,
            centered: state.Phase is not (NativePhase.Ready or NativePhase.Loading or NativePhase.Idle),
            maxWidth: 560 + 2 * gutter);
    }

    private static Surface Header(NativeFlashcardState state, NextStyle style)
    {
        var correct = $"{state.CorrectCount.ToString(CultureInfo.CurrentCulture)} {Text(NativeFlashcardText.Correct)}";
        var incorrect =
            $"{state.IncorrectCount.ToString(CultureInfo.CurrentCulture)} {Text(NativeFlashcardText.Incorrect)}";
        return new Surface("native.flashcards.header")
        {
            Axis = "horizontal",
            Spacing = SourceUiLayout.ItemGap,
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
                            SourceTextRole.Body2, NextTextTone.Secondary),
                    ],
                },
                new Surface("native.flashcards.tallies")
                {
                    Axis = "horizontal",
                    Spacing = 4,
                    Children =
                    [
                        style.Text(NativeFlashcardAccess.CorrectTally, correct, SourceTextRole.Body2,
                            NextTextTone.Success),
                        style.Text("native.flashcards.tallies.separator", "·", SourceTextRole.Body2,
                            NextTextTone.Secondary),
                        style.Text(NativeFlashcardAccess.IncorrectTally, incorrect, SourceTextRole.Body2,
                            NextTextTone.Danger),
                    ],
                },
            ],
        };
    }

    private ActionButton Card(NativeFlashcard card, NativeFlashcardState state, NextStyle style)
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
                        style.Text(NativeFlashcardAccess.Card + ".term", term, SourceTextRole.Display,
                            NextTextTone.Primary, speechLanguage: speech),
                    ],
                },
            ],
        };
    }

    private Surface Answers(NativeFlashcardState state, NextStyle style)
    {
        var appearance = style.Appearance;
        return new Surface("native.flashcards.answers")
        {
            Axis = "horizontal",
            Spacing = SourceUiLayout.ItemGap,
            FlexibleWidth = true,
            Children =
            [
                Answer(NativeFlashcardAccess.Incorrect, "arrow.left", Text(NativeFlashcardText.Incorrect),
                    appearance.Danger, leadingSymbol: true, !state.IsAnimating,
                    () => Fire(token => _presenter.AnswerAsync(false, token)), style),
                Answer(NativeFlashcardAccess.Correct, "arrow.right", Text(NativeFlashcardText.Correct),
                    appearance.Success, leadingSymbol: false, !state.IsAnimating,
                    () => Fire(token => _presenter.AnswerAsync(true, token)), style),
            ],
        };
    }

    /// <summary>Source style.OutlineButton with a coloured "symbol + label" (full width).</summary>
    private static ActionButton Answer(string id, string symbol, string label, SourceColorPair ink, bool leadingSymbol,
        bool enabled, Action action, NextStyle style)
    {
        var appearance = style.Appearance;
        var glyph = new Symbol(id + ".symbol")
        {
            Name = symbol,
            ColorLight = ink.Light,
            ColorDark = ink.Dark,
            // Source SourceUiStyle.SizeGlyphsBesideTitle: the glyph is fixed at the Button role size.
            Size = SourceUiTypography.For(SourceTextRole.Button, style.ViewportWidth,
                style.Selection.FontScale, style.Selection.ThemeId).Size,
        };
        var text = style.Text(id + ".text", label, SourceTextRole.Button, color: ink);
        var corners = appearance.Selection.ThemeId == "sketchy" ? "255,25,25,225,225,25,25,255" : string.Empty;
        return new ActionButton(id)
        {
            Style = "bootstrap",
            IsEnabled = enabled,
            DisabledOpacity = 0.65,
            FlexibleWidth = true,
            FrameAlignment = "center",
            MinHeight = SourceUiLayout.MinimumTouchHeight,
            PaddingTop = 6,
            PaddingBottom = 6,
            PaddingLeading = SourceUiAppearance.BootstrapCustomButtonHorizontalPadding(style.ViewportWidth),
            PaddingTrailing = SourceUiAppearance.BootstrapCustomButtonHorizontalPadding(style.ViewportWidth),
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

    private Surface Summary(NativeFlashcardState state, NextStyle style)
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
                    NextActivityParts.Stat(NativeFlashcardAccess.SummaryCorrect,
                        state.CorrectCount.ToString(CultureInfo.CurrentCulture), Text(NativeFlashcardText.Correct),
                        appearance.Success, style, 0),
                    NextActivityParts.Stat(NativeFlashcardAccess.SummaryIncorrect,
                        state.IncorrectCount.ToString(CultureInfo.CurrentCulture),
                        Text(NativeFlashcardText.Incorrect), appearance.Danger, style, 0),
                    NextActivityParts.Stat(NativeFlashcardAccess.SummaryTotal,
                        results.Length.ToString(CultureInfo.CurrentCulture), Text(NativeFlashcardText.Total),
                        appearance.Text, style, 0),
                ],
            },
            new Divider("native.flashcards.summary.divider"),
        };
        foreach (var result in results)
        {
            var id = $"{NativeFlashcardAccess.SummaryRow}.{result.Card.Index}";
            var mark = result.WasCorrect ? appearance.Success : appearance.Danger;
            rows.Add(new Surface(id)
            {
                Axis = "horizontal",
                Spacing = SourceUiLayout.ItemGap,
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
                        ImageScale = NextStyle.SourceImageScale,
                    },
                    style.Text(id + ".target", result.Card.TargetTerm, SourceTextRole.Body1Bold,
                        NextTextTone.Primary, speechLanguage: NativeFlashcardText.TargetSpeechLanguage),
                    style.Text(id + ".arrow", "→", SourceTextRole.Body1, NextTextTone.Secondary),
                    style.Text(id + ".native", result.Card.NativeTerm, SourceTextRole.Body1),
                ],
            });
        }
        return new Surface(NativeFlashcardAccess.Summary)
        {
            Spacing = SourceUiLayout.PageGap,
            FlexibleWidth = true,
            Alignment = "center",
            FrameAlignment = "center",
            Children =
            [
                NextActivityParts.Heading("native.flashcards.summary.title", "checklist",
                    Text(NativeFlashcardText.Summary), style),
                // Source style.Card(list, maxWidth: 560) (Features/Activities/FlashcardScreen.cs:322).
                style.Card("native.flashcards.summary.card", [.. rows], spacing: SourceUiLayout.ItemGap,
                    maxWidth: 560),
                NextStyle.CenteredRow(NativeFlashcardAccess.Done + ".frame",
                    style.Button(NativeFlashcardAccess.Done, Text(NativeFlashcardText.Done), _host.Exit,
                        NextButtonRole.Secondary)),
            ],
        };
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
