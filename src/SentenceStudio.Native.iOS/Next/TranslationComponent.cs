using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// The Translation page (source TranslationScreen): the intro, then the feedback card over the
// docked prompt bar (prompt, word blocks, the answer row and the previous / next row).
internal sealed class TranslationComponent : Component, INextActivity
{
    private readonly NextActivityHost _host;
    private readonly NativeTranslationPresenter _presenter;
    private long _toastClosedId;
    private bool _inputFocused;

    internal TranslationComponent(NextActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeTranslationPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeTranslationText.Title;

    Component INextActivity.Component => this;

    public Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _presenter.OpenAsync(launch, cancellationToken);

    public Task ExitAsync(CancellationToken cancellationToken) => _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => NextApplicationController.Text(key);

    private void OnStateChanged(NativeTranslationState state) => _host.Publish();

    // Grading can take seconds and must not disable Back; the presenter serializes commands.
    private void Fire(Func<CancellationToken, Task<NativeTranslationState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeTranslationState>> action)
    {
        try
        {
            await action(_host.Lifetime);
        }
        catch (OperationCanceledException) when (_host.Lifetime.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // Source: the presenter reports its own failures; an unexpected one is only logged.
            _host.Logger?.LogError(ex, "Next Translation action failed.");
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
        var state = _presenter.State;
        var style = _host.Style();
        var items = new List<Element>();
        var ready = false;
        if (state.Phase != NativePhase.Blocked
            && NextActivityParts.Banners("native.message.banner", NativeTranslationAccess.Notice,
                NativeMessages.Banners(state.Notice), style) is { } banner)
            items.Add(banner);
        switch (state.Phase)
        {
            case NativePhase.Idle:
            case NativePhase.Loading:
                items.AddRange(NextActivityParts.Loading(NativeTranslationAccess.Loading,
                    Text(NativeTranslationText.Loading), style));
                break;
            case NativePhase.Summary:
                items.Add(Summary(state, style));
                break;
            case NativePhase.Ready when state.ShowIntro:
                items.Add(Intro(state, style));
                break;
            case NativePhase.Ready:
                if (state.Feedback is { } feedback)
                    items.Add(Feedback(state, feedback, style));
                ready = true;
                break;
            default:
                // Empty, Blocked and Error offer only Go Back (source empty state).
                var empty = state.Phase == NativePhase.Empty;
                items.AddRange(NextActivityParts.EmptyOrError(empty,
                    empty ? NativeTranslationAccess.Empty : NativeTranslationAccess.Error,
                    Text(state.ErrorKey ?? NativeTranslationText.NoSentences), NativeTranslationAccess.EmptyBack,
                    _host.Exit, style));
                break;
        }
        var scroll = NextActivityParts.Page(NativeTranslationAccess.Screen, "native.translation.content",
            Text(NativeTranslationText.Title), items, style, clearFocus: ClearFocus);
        // The root stays the same BottomInset on every path; only an active sentence adds the bar.
        var inset = new AppBottomInset("native.translation.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = ready ? [scroll, InputBar(state, style)] : [scroll],
        };
        var toast = state.Phase != NativePhase.Blocked
            && NativeMessages.LatestToast(state.Notice) is { } latest && latest.Id > _toastClosedId
                ? latest : null;
        return style.MessageToast("native.translation.toast", toast, id =>
        {
            if (id <= _toastClosedId)
                return;
            _toastClosedId = id;
            _host.Publish();
        }, inset);
    }

    private Surface Intro(NativeTranslationState state, NextStyle style)
    {
        var rows = new List<Element>();
        if (!string.IsNullOrWhiteSpace(state.IntroResourceTitle))
            rows.Add(style.Text(NativeTranslationAccess.IntroResource,
                $"{Text(NativeTranslationText.IntroResource)}: {state.IntroResourceTitle}",
                SourceTextRole.Caption1, NextTextTone.Secondary));
        if (!state.IntroVocabulary.IsDefaultOrEmpty)
        {
            rows.Add(Heading("native.translation.intro.vocabulary.heading", "list.bullet.rectangle",
                NativeTranslationText.IntroVocabulary, style));
            rows.Add(new Surface(NativeTranslationAccess.IntroVocabulary)
            {
                Spacing = 4,
                FlexibleWidth = true,
                Alignment = "leading",
                Children = [.. state.IntroVocabulary.Select((word, index) => Bullet(
                    $"{NativeTranslationAccess.IntroVocabulary}.{index}",
                    string.IsNullOrEmpty(word.Native) ? word.Target : $"{word.Target} — {word.Native}",
                    true, style))],
            });
        }
        if (!state.IntroGrammar.IsDefaultOrEmpty)
        {
            rows.Add(Heading("native.translation.intro.grammar.heading", "graduationcap",
                NativeTranslationText.IntroGrammar, style));
            rows.Add(new Surface(NativeTranslationAccess.IntroGrammar)
            {
                Spacing = 4,
                FlexibleWidth = true,
                Alignment = "leading",
                Children = [.. state.IntroGrammar.Select((line, index) => Bullet(
                    $"{NativeTranslationAccess.IntroGrammar}.{index}", line, false, style))],
            });
        }
        return new Surface(NativeTranslationAccess.Intro)
        {
            Spacing = 24,
            FlexibleWidth = true,
            // The reference build draws the intro title at the leading edge.
            Alignment = "leading",
            FrameAlignment = "leading",
            Children =
            [
                NextActivityParts.Heading("native.translation.intro.title", "bookmark.fill",
                    Text(NativeTranslationText.IntroTitle), style, AppColors.Primary),
                // Source style.Card(card, maxWidth: 560) (Features/Activities/TranslationScreen.cs:162).
                style.Card("native.translation.intro.card", [.. rows], spacing: SourceUiLayout.ItemGap,
                    maxWidth: 560),
                NextStyle.CenteredRow("native.translation.start.frame",
                    style.Button(NativeTranslationAccess.Start, Text(NativeTranslationText.Start),
                        () => Fire(_presenter.StartAsync))),
            ],
        };
    }

    private static Surface Heading(string key, string symbol, string textKey, NextStyle style) => new(key)
    {
        Axis = "horizontal",
        Spacing = 8,
        Children =
        [
            NextStyle.Glyph(key + ".icon", symbol, AppColors.Text, imageScale: NextStyle.SourceImageScale),
            style.Text(key + ".text", Text(textKey), SourceTextRole.Title3, heading: true),
        ],
    };

    private static Surface Bullet(string key, string line, bool strong, NextStyle style) => new(key)
    {
        Axis = "horizontal",
        Spacing = 6,
        FlexibleWidth = true,
        Alignment = "top",
        Children =
        [
            style.Text(key + ".dot", "•", SourceTextRole.Body2, NextTextTone.Secondary),
            style.Text(key + ".text", line, SourceTextRole.Body2, strong: strong),
        ],
    };

    private Surface Feedback(NativeTranslationState state, NativeTranslationFeedback feedback, NextStyle style)
    {
        var rows = new List<Element>();
        if (!string.IsNullOrWhiteSpace(feedback.SubmittedInput))
            rows.Add(new Surface(NativeTranslationAccess.FeedbackInput)
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Children =
                [
                    NextStyle.Glyph(NativeTranslationAccess.FeedbackInput + ".icon", "quote.bubble",
                        AppColors.Secondary, imageScale: NextStyle.SourceImageScale),
                    style.Text(NativeTranslationAccess.FeedbackInput + ".text", feedback.SubmittedInput,
                        SourceTextRole.Body1, speechLanguage: "ko-KR"),
                ],
            });
        var scores = new List<Element>();
        if (feedback.Accuracy > 0)
            scores.Add(NextActivityParts.Score(NativeTranslationAccess.Accuracy, feedback.Accuracy,
                Text(NativeTranslationText.Accuracy), style));
        if (feedback.Fluency > 0)
            scores.Add(NextActivityParts.Score(NativeTranslationAccess.Fluency, feedback.Fluency,
                Text(NativeTranslationText.Fluency), style));
        if (scores.Count > 0)
            rows.Add(new Surface("native.translation.feedback.scores.frame")
            {
                FlexibleWidth = true,
                FrameAlignment = "trailing",
                Children = [new Surface("native.translation.feedback.scores")
                {
                    Axis = "horizontal",
                    Spacing = 16,
                    Children = [.. scores],
                }],
            });
        if (!string.IsNullOrEmpty(feedback.RecommendedTranslation))
            rows.Add(style.Text(NativeTranslationAccess.Suggested,
                $"{Text(NativeTranslationText.Suggested)} {feedback.RecommendedTranslation}",
                SourceTextRole.Small, NextTextTone.Secondary));
        if (feedback.HasDetails)
        {
            rows.Add(new ActionButton(NativeTranslationAccess.DetailsToggle)
            {
                Style = "plain",
                AccessibilityText = Text(NativeTranslationText.ShowDetails),
                AccessibilitySelected = state.DetailsExpanded,
                Action = () => Fire(_presenter.ToggleDetailsAsync),
                Children =
                [
                    new Surface(NativeTranslationAccess.DetailsToggle + ".row")
                    {
                        Axis = "horizontal",
                        Spacing = 6,
                        Children =
                        [
                            NextStyle.Glyph(NativeTranslationAccess.DetailsToggle + ".icon",
                                state.DetailsExpanded ? "chevron.down" : "chevron.right", AppColors.Secondary, imageScale: NextStyle.SourceImageScale),
                            style.Text(NativeTranslationAccess.DetailsToggle + ".text",
                                Text(NativeTranslationText.ShowDetails), SourceTextRole.Caption1,
                                NextTextTone.Secondary),
                        ],
                    },
                ],
            });
            if (state.DetailsExpanded)
            {
                var details = new List<Element>();
                void Detail(string id, string label, string value)
                {
                    if (!string.IsNullOrEmpty(value))
                        details.Add(style.Text(id, $"{label} {value}", SourceTextRole.Small, NextTextTone.Secondary));
                }
                Detail(NativeTranslationAccess.Details + ".accuracy", $"{Text(NativeTranslationText.Accuracy)}:",
                    feedback.AccuracyExplanation);
                Detail(NativeTranslationAccess.Details + ".fluency", $"{Text(NativeTranslationText.Fluency)}:",
                    feedback.FluencyExplanation);
                Detail(NativeTranslationAccess.Details + ".notes", Text(NativeTranslationText.Notes),
                    feedback.GrammarNotes);
                rows.Add(new Surface(NativeTranslationAccess.Details)
                {
                    Spacing = 4,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    Children = [.. details],
                });
            }
        }
        return style.Card(NativeTranslationAccess.Feedback, [.. rows], spacing: SourceUiLayout.ItemGap, padding: 12);
    }

    private Surface InputBar(NativeTranslationState state, NextStyle style)
    {
        var rows = new List<Element>
        {
            style.Text(NativeTranslationAccess.Prompt, state.Prompt, SourceTextRole.Title3),
        };
        if (state.ShowsBlocks)
            rows.Add(AppFlowLayout.Make(NativeTranslationAccess.Blocks, 8, 8, [.. state.Blocks.Select((block, index) => (Element)style.Button(
                    $"{NativeTranslationAccess.Block}.{index}", block,
                    () => Fire(token => _presenter.UseBlockAsync(index, token)), NextButtonRole.Outline,
                    accessibilityText: block, textRole: SourceTextRole.Small))]));

        var placeholder = string.Format(CultureInfo.CurrentCulture, Text(NativeTranslationText.TranslateTo),
            state.TargetLanguage);
        var field = NextActivityParts.Field(NativeTranslationAccess.Answer, placeholder, state.Input, value =>
        {
            // Store only; re-render only when Grade's availability changes, so a Hangul
            // composition is not replaced on each key.
            var could = _presenter.State.CanGrade;
            _presenter.SetInput(value);
            if (_presenter.State.CanGrade != could)
                _host.Publish();
        }, Grade, true, _inputFocused, ChangeFocus);
        Element grade = state.IsGrading
            ? NextActivityParts.BusyButton(NativeTranslationAccess.Grading, Text(NativeTranslationText.Grade), style)
            : style.Button(NativeTranslationAccess.Grade, Text(NativeTranslationText.Grade), Grade,
                enabled: state.CanGrade, customAvailability: true);
        rows.Add(new Surface("native.translation.answer.row")
        {
            Axis = "horizontal",
            Spacing = SourceUiLayout.ItemGap,
            FlexibleWidth = true,
            Alignment = "center",
            Children =
            [
                style.InputBox("native.translation.answer.box", field),
                style.Button(NativeTranslationAccess.ModeToggle,
                    Text(state.BlocksMode ? NativeTranslationText.Type : NativeTranslationText.Blocks),
                    () => Fire(_presenter.ToggleInputModeAsync), NextButtonRole.Secondary),
                grade,
            ],
        });
        rows.Add(NextActivityParts.Navigator("native.translation.navigator", NativeTranslationAccess.Previous,
            NativeTranslationAccess.Position, NativeTranslationAccess.Next, state.Index, state.Count,
            state.CanGoPrevious, !state.IsGrading, () => Fire(_presenter.PreviousAsync),
            () => Fire(_presenter.NextAsync), style, bordered: false));
        // Source: the bar is padded 10 and the gutter on the card surface.
        return NextActivityParts.DockedBar("native.translation.input-bar", [.. rows], style,
            SourceUiLayout.ItemGap, 10, AppColors.Card);
    }

    private void Grade()
    {
        _inputFocused = false;
        Fire(_presenter.GradeAsync);
    }

    private Surface Summary(NativeTranslationState state, NextStyle style)
    {
        var appearance = style.Appearance;
        return new Surface(NativeTranslationAccess.Summary)
        {
            Spacing = SourceUiLayout.PageGap,
            FlexibleWidth = true,
            Alignment = "center",
            FrameAlignment = "center",
            Children =
            [
                NextActivityParts.Heading("native.translation.summary.title", "checkmark.rectangle.stack",
                    Text(NativeTranslationText.SessionComplete), style),
                // Source style.Card(stats, maxWidth: 340) (Features/Activities/TranslationScreen.cs:373).
                NextActivityParts.StatsCard("native.translation.summary.card",
                [
                    NextActivityParts.Stat(NativeTranslationAccess.SummaryGraded,
                        state.GradedCount.ToString(CultureInfo.CurrentCulture), Text(NativeTranslationText.Graded),
                        appearance.Success, style),
                    NextActivityParts.Stat(NativeTranslationAccess.SummaryAccuracy, $"{state.AverageAccuracy}%",
                        Text(NativeTranslationText.AvgAccuracy), appearance.Primary, style),
                    NextActivityParts.Stat(NativeTranslationAccess.SummaryFluency, $"{state.AverageFluency}%",
                        Text(NativeTranslationText.AvgFluency), appearance.InfoAlertText, style),
                ], 24, SourceUiLayout.LargeCardInset, 340),
                NextStyle.CenteredRow("native.translation.continue.frame",
                    style.Button(NativeTranslationAccess.Continue, Text(NativeTranslationText.ContinuePractice),
                        () => Fire(_presenter.ContinueAsync))),
                NextStyle.CenteredRow("native.translation.done.frame",
                    style.Button(NativeTranslationAccess.Done, Text(NativeTranslationText.Done), _host.Exit,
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
