using System.Collections.Immutable;
using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Translation (iOS TranslationComponent), on the screen the activities share: what will be needed, then
/// each sentence on one side and its translation, typed or put together from tiles, on the other. Grading
/// and saving are the presenter's.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private static readonly ActivityScreenIds TranslationScreen = new(NativeTranslationAccess.Screen, NativeTranslationAccess.Subject, NativeTranslationAccess.Action);

    private static readonly TranslationText TranslationWords = new(Localize);

    private readonly LineDraft _translationLine = new();

    private NativeTranslationPresenter? _translation;

    internal NativeTranslationState Translation { get; private set; } = new(NativePhase.Loading);

    private async Task OpenTranslationAsync(NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        if (ActivityServices is not { } services)
            return;
        var presenter = services.GetRequiredService<NativeTranslationPresenter>();
        presenter.StateChanged += OnTranslationChanged;
        _translation = presenter;
        Publish(() =>
        {
            Translation = new(NativePhase.Loading);
            _translationLine.Clear();
        });
        await presenter.OpenAsync(launch, cancellationToken);
        Publish(() => ShowTranslation(presenter));
    }

    private async Task ExitTranslationAsync(CancellationToken cancellationToken)
    {
        if (_translation is { } presenter)
            await presenter.ExitAsync(cancellationToken);
    }

    private void ReleaseTranslation()
    {
        if (_translation is { } presenter)
        {
            presenter.StateChanged -= OnTranslationChanged;
            presenter.Dispose();
        }
        _translation = null;
    }

    private void OnTranslationChanged(NativeTranslationState state)
    {
        if (_translation is { } presenter)
            Publish(() => ShowTranslation(presenter));
    }

    /// <summary>The presenter's state as it is now: a published one can be older than what was typed since. The one it leaves with is not drawn.</summary>
    private void ShowTranslation(NativeTranslationPresenter presenter)
    {
        if (!ReferenceEquals(_translation, presenter) || presenter.State is not { Destination: NativeDestination.Activity } state)
            return;
        Translation = state;
        _translationLine.Follow(state.Input);
    }

    private void TranslationCommand(Func<NativeTranslationPresenter, CancellationToken, Task> command)
    {
        if (_translation is not { } presenter)
            return;
        presenter.SetInput(_translationLine.Give());
        _ = RunActivityAsync(token => command(presenter, token), () => ShowTranslation(presenter));
    }

    private void GradeTranslation() => TranslationCommand((presenter, token) => presenter.State.CanGrade ? presenter.GradeAsync(token) : Task.CompletedTask);

    /// <summary>The page is drawn again only when what was typed uses another tile.</summary>
    private void TranslationTyped()
    {
        if (_translation is not { } presenter)
            return;
        presenter.SetInput(_translationLine.Give());
        if (presenter.State is { ShowsBlocks: true } typed && !typed.Tiles.SequenceEqual(Translation.Tiles))
            Publish(() => ShowTranslation(presenter));
    }

    // ---- The screen ---------------------------------------------------------------------------

    private ComposableNode RenderTranslation(AndroidVisualPalette palette)
    {
        var state = Translation;
        return RenderActivityScreen(TranslationScreen, ScreenHeader(Localize(NativeTranslationText.Title), palette, back: true, backAutomationId: NativeTranslationAccess.Back),
            two => TranslationPage(state, two, palette), state is { IsWriting: true, ShowsBlocks: false }, $"{state.Phase}:{state.ShowIntro}:{state.Index}:{state.IsWriting}", palette);
    }

    private ActivityPage TranslationPage(NativeTranslationState state, bool two, AndroidVisualPalette palette)
    {
        List<ComposableNode> notices = MessageBanners(state.Notice, palette, NativeTranslationAccess.Notice) is { } banner ? [banner] : [];
        switch (state)
        {
            case { Phase: NativePhase.Idle or NativePhase.Loading }:
                // On the panel that then says what they are.
                var wait = new CircularProgressIndicator
                {
                    Modifier = Modifier.Size(32).TestTag(NativeTranslationAccess.Loading).Semantics(semantics => semantics.ContentDescription(Localize(NativeTranslationText.Loading))),
                    Color = palette.OnPrimary,
                };
                return new(_ => new(ActivityChapterLabel(NativeTranslationAccess.Title, Localize(NativeTranslationText.Title), palette),
                        [wait, ActivityMessage(NativeTranslationAccess.Loading + ".text", TranslationWords.Sentence.Format("Sentence_Making", NativeTranslationPresenter.SentenceCount), two, palette)], []),
                    _ => new([], [], []), [], Chapter: true);
            case { Phase: NativePhase.Ready, ShowIntro: true }:
                return TranslationStartPage(state, notices, two, palette);
            case { Phase: NativePhase.Ready, Feedback: { } feedback }:
                var next = Action(TranslationWords["DailyReview_Next"], NativeTranslationAccess.Next, () => TranslationCommand((presenter, token) => presenter.NextAsync(token)), true);
                return SentenceFeedbackPage(NativeTranslationAccess.Feedback, TranslationWords.Sentence.Feedback(feedback, LanguageName(state.TargetLanguage)),
                    [.. notices, TranslationProgress(state, tight: false, palette)], null, state.ShowsSaveToWords
                        ? ActivityPair(TranslationScreen, Action(Localize(state.IsSavedToWords ? NativeTranslationText.SavedToWords : "Translation_SaveToMyWords"), NativeTranslationAccess.SaveToWords,
                            () => TranslationCommand((presenter, token) => presenter.SaveToWordsAsync(token)), state.CanSaveToWords, primary: false), next)
                        : [next], two, palette);
            case { Phase: NativePhase.Ready }:
                return TranslationLinePage(state, notices, two, palette);
            case { Phase: NativePhase.Summary }:
                return SentenceFinishPage(NativeTranslationAccess.Summary, NativeTranslationAccess.Title, TranslationWords.Finish(state.Sentences), notices, null,
                [
                    Action(TranslationWords.More(NativeTranslationPresenter.SentenceCount), NativeTranslationAccess.Continue,
                        () => TranslationCommand((presenter, token) => presenter.ContinueAsync(token)), !Busy.Value),
                    .. ActivityPair(TranslationScreen, Action(TranslationWords["Cloze_Finish"], NativeTranslationAccess.Done, ExitActivity, !Busy.Value, primary: false),
                        Action(TranslationWords.Again(state.Count), NativeTranslationAccess.Repeat,
                            () => TranslationCommand((presenter, token) => presenter.RepeatAsync(token)), !Busy.Value, primary: false)),
                ], two, palette);
        }
        var empty = state.Phase == NativePhase.Empty;
        return ActivityStopped(empty ? NativeTranslationAccess.Empty : NativeTranslationAccess.Error, empty, Localize(state.ErrorKey ?? NativeTranslationText.NoSentences),
            state.Phase == NativePhase.Blocked ? [] : notices, [Action(Localize(NativeTranslationText.GoBack), NativeTranslationAccess.EmptyBack, ExitActivity, !Busy.Value)], palette);
    }

    private ComposableNode TranslationProgress(NativeTranslationState state, bool tight, AndroidVisualPalette palette) =>
        RoundProgress(NativeTranslationAccess.Progress, state.Marks, TranslationWords.Progress(state.Index + 1, state.Count), tight, palette);

    // ---- The start ----------------------------------------------------------------------------

    /// <summary>What will be needed, before the first sentence.</summary>
    private ActivityPage TranslationStartPage(NativeTranslationState state, List<ComposableNode> notices, bool two, AndroidVisualPalette palette)
    {
        List<ComposableNode> message = [ActivityMessage(NativeTranslationAccess.Intro, TranslationWords.Start(state.Count, LanguageName(state.TargetLanguage)), two, palette)];
        if (state.IntroResourceTitle.Length > 0)
            message.Add(ActivityUnder(NativeTranslationAccess.IntroResource, $"{Localize(NativeTranslationText.IntroResource)} {state.IntroResourceTitle}", two, palette));
        List<ComposableNode> rows = [.. notices];
        if (!state.IntroVocabulary.IsDefaultOrEmpty)
        {
            rows.Add(ActivityGroupTitle(NativeTranslationAccess.IntroVocabulary, TranslationWords["Translation_WordsNeeded"], palette));
            rows.AddRange(IntroWords(state.IntroVocabulary, ActivityStacks ? 1 : 2, palette));
        }
        if (!state.IntroGrammar.IsDefaultOrEmpty)
        {
            rows.Add(ActivityGroupTitle(NativeTranslationAccess.IntroGrammar, TranslationWords["Translation_GrammarToUse"], palette));
            rows.AddRange(state.IntroGrammar.Select((line, at) => ActivitySized($"{NativeTranslationAccess.IntroGrammar}.{at}", line, 18, palette.Text)));
        }
        return new(_ => new(ActivityChapterLabel(NativeTranslationAccess.Title, Localize(NativeTranslationText.Title), palette), message,
                [ActivityChapterButton(NativeTranslationAccess.Start, Localize(NativeTranslationText.Start), () => TranslationCommand((presenter, token) => presenter.StartAsync(token)), palette)]),
            _ => new(rows, [], []), [], Chapter: true);
    }

    private IEnumerable<ComposableNode> IntroWords(ImmutableArray<NativeTranslationIntroWord> words, int columns, AndroidVisualPalette palette)
    {
        for (var from = 0; from < words.Length; from += columns)
        {
            var row = new Row(Arrangement.SpacedBy(12)) { Modifier.FillMaxWidth() };
            for (var at = from; at < from + columns; at++)
            {
                if (at >= words.Length)
                {
                    row.Add(new Spacer(Modifier.Weight(1f)));
                    continue;
                }
                var (id, word) = ($"{NativeTranslationAccess.IntroVocabulary}.{at}", words[at]);
                row.Add(new Column
                {
                    Modifier.Weight(1f).TestTag(id).ClearAndSetSemantics(JoinSaid(", ", word.Target, word.Native)),
                    ActivitySized(id + ".word", WholeWords(word.Target), 20, palette.Text, FontWeight.SemiBold),
                    ActivitySmall(id + ".meaning", word.Native, palette),
                });
            }
            yield return row;
        }
    }

    // ---- A sentence ---------------------------------------------------------------------------

    private ActivityPage TranslationLinePage(NativeTranslationState state, List<ComposableNode> notices, bool two, AndroidVisualPalette palette)
    {
        var language = LanguageName(state.TargetLanguage);
        var buttons = FollowingButtons(() => TranslationButtons(state with { Input = _translationLine.Text }, alone: false));
        List<ComposableNode> Top(bool tight)
        {
            List<ComposableNode> top = [.. notices, TranslationProgress(state, tight, palette)];
            if (!tight)
                top.Add(ActivitySmall(NativeTranslationAccess.Instruction, TranslationWords.Instruction(state.ShowsBlocks, language), palette));
            return top;
        }
        ComposableNode Prompt(double sp) => ActivityTitle(NativeTranslationAccess.Prompt, state.Prompt, sp, palette.Text);
        ComposableNode Line(double dp) => TypingLine(NativeTranslationAccess.Answer, TranslationWords.Sentence.Format("DailyReview_YourSentence", language), $"{state.Index}",
            _translationLine.Field, wraps: true, again: false, enabled: !state.IsGrading, dp, TranslationTyped, GradeTranslation, palette, keyboard: !state.ShowsBlocks);
        List<ComposableNode> tiles = !state.ShowsBlocks ? []
            : [new Spacer(Modifier.Height(1)), WordChips(NativeTranslationAccess.Blocks, state.Tiles.Select(tile => new WordChip(tile.AccessibilityId, tile.Text,
                tile.Used ? TranslationWords.Sentence.Format("Translation_TileUsed", tile.Text) : tile.Text,
                () => TranslationCommand((presenter, token) => presenter.UseBlockAsync(tile.Index, token)), tile.Used)), two ? 24 : 21, !state.IsGrading, palette)];
        if (two)
        {
            var flat = NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale);
            return new(_ => new(Top(flat), [Prompt(flat ? 24 : 30)], []),
                room => new([], flat ? [.. FlatAnswer(NativeTranslationAccess.Answer, null, room, buttons, oneButton: false, Line, palette), .. tiles] : [Line(SentenceDp(38)), .. tiles], []),
                flat ? [] : buttons, Flat: flat);
        }
        return new(room =>
        {
            var tight = room.Height < ShortActivity * WindowFontScale;
            return new([.. Top(tight), Prompt(tight ? 22 : 26)], [Line(SentenceDp(28)), .. tiles], []);
        }, null, buttons, Flat: true, Main: state.ShowsBlocks ? null : FollowingButtons(() => TranslationButtons(state with { Input = _translationLine.Text }, alone: true)));
    }

    /// <param name="alone">There is room for the main one only.</param>
    private List<ComposableNode> TranslationButtons(NativeTranslationState state, bool alone)
    {
        if (state.IsGrading)
            return [BusyAction(NativeTranslationAccess.Grade, TranslationWords["DailyReview_Grading"])];
        ComposableNode Skip() => Action(TranslationWords["Translation_Skip"], NativeTranslationAccess.Skip, () => TranslationCommand((presenter, token) => presenter.SkipAsync(token)), true, primary: false);
        var check = Action(TranslationWords["DailyReview_Check"], NativeTranslationAccess.Grade, GradeTranslation, state.CanGrade);
        // Checking failed: it can be tried again or passed.
        if (state.GradeFailed && state.CanGrade)
            return alone ? [check] : ActivityPair(TranslationScreen, Skip(), check);
        var main = state.CanSkip ? Skip() : check;
        return alone || state.Blocks.IsDefaultOrEmpty ? [main]
            : ActivityPair(TranslationScreen, Action(TranslationWords[state.BlocksMode ? "Cloze_TypeInstead" : "Translation_UseTiles"], NativeTranslationAccess.ModeToggle,
                () => TranslationCommand((presenter, token) => presenter.ToggleInputModeAsync(token)), true, primary: false), main);
    }
}
