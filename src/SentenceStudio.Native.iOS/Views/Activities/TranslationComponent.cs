using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Reading;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// Translation, in the screen the activities share: what will be needed, then each sentence on one side
/// and its translation, typed or put together from tiles, on the other. Grading and saving are the presenter's.
/// </summary>
internal sealed class TranslationComponent : Component, IActivityPage, IActivityPractice
{
    private readonly ActivityHost _host;
    private readonly NativeTranslationPresenter _presenter;
    private readonly TranslationText _text = new(AppController.Text);
    private readonly Announcer _announcer = new();
    private readonly ActivityScreen _screen;
    private readonly TypingLine _line;
    private NativeTranslationState _state = new(NativePhase.Loading);

    internal TranslationComponent(ActivityHost host)
    {
        _host = host;
        _screen = new(host, new(NativeTranslationAccess.Screen, NativeTranslationAccess.Subject, NativeTranslationAccess.Action, NativeTranslationAccess.Title));
        _line = new(host, NativeTranslationAccess.Answer, () => _state.Input, Typed, Grade);
        _presenter = host.Services.GetRequiredService<NativeTranslationPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeTranslationText.Title;

    Component IActivityPage.Component => this;

    public bool HasPracticed => _state.Sentences.Length > 0;

    public bool IsRoundOver => _state.Phase == NativePhase.Summary;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private void OnStateChanged(NativeTranslationState state)
    {
        _state = state;
        // The keyboard comes with the line, not with the tiles, and again after a sentence that could not be graded.
        _line.FocusFor(state is { IsWriting: true, IsGrading: false, ShowsBlocks: false } ? state.Index.ToString() : null);
        _host.Publish();
    }

    // Grading can take seconds and must not disable Back; the presenter serializes commands.
    private void Fire(Func<CancellationToken, Task<NativeTranslationState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeTranslationState>> action)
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
            _host.Logger?.LogError(ex, "Translation action failed.");
            _state = _state with { Notice = NativeMessage.Error(NativeText.UnexpectedError) };
        }
        _host.Publish();
    }

    private void Grade()
    {
        if (_state.CanGrade)
            Fire(_presenter.GradeAsync);
    }

    /// <summary>Takes what was typed. It is drawn again when that uses another tile.</summary>
    private bool Typed(string text)
    {
        var before = _state;
        _presenter.SetInput(text);
        _state = _presenter.State;
        return _state.ShowsBlocks && !before.Tiles.SequenceEqual(_state.Tiles);
    }

    private string Speech => ReadingText.PassageLanguageTag(_state.TargetLanguage, null) ?? string.Empty;
    private string Target => AppController.LanguageName(_state.TargetLanguage);

    protected override Element Body() => _screen.Root(Layout(_state, _host.Style()));

    private Element Layout(NativeTranslationState state, AppStyle style)
    {
        var parts = new SentenceParts(_screen, Speech, style);
        var notices = ActivityScreen.Notices(NativeTranslationAccess.Notice, state.Notice is { } notice ? [notice] : [], style);
        switch (state)
        {
            case { Phase: NativePhase.Idle or NativePhase.Loading }:
                // On the panel that then says what they are.
                return _screen.Chapter(new(AppController.Text(NativeTranslationText.Title),
                    [ActivityScreen.Waiting(NativeTranslationAccess.Loading), ActivityScreen.Message(NativeTranslationAccess.Loading + ".text", _text.Sentence.Format("Sentence_Making", NativeTranslationPresenter.SentenceCount), _screen.TwoPanes(style), style)], []),
                    [], [], [], [], style);
            case { Phase: NativePhase.Ready, ShowIntro: true }:
                return StartLayout(state, notices, style);
            case { Phase: NativePhase.Ready, Feedback: { } feedback }:
                _screen.Shows(state.Index + 1);
                var said = _text.Sentence.Feedback(feedback, Target);
                var next = style.Button(NativeTranslationAccess.Next, _text["DailyReview_Next"], () => Fire(_presenter.NextAsync), fullWidth: true,
                    announcement: said.Spoken, announcementRequest: _announcer.Request(said.Spoken));
                return parts.Feedback(NativeTranslationAccess.Feedback, said, [.. notices, Progress(state, false, style)], null, [state.ShowsSaveToWords
                    ? _screen.Pair(style, style.Button(NativeTranslationAccess.SaveToWords, AppController.Text(state.IsSavedToWords ? NativeTranslationText.SavedToWords : "Translation_SaveToMyWords"),
                        () => Fire(_presenter.SaveToWordsAsync), AppButtonRole.Secondary, state.CanSaveToWords, fullWidth: true, customAvailability: true), next)
                    : next]);
            case { Phase: NativePhase.Ready }:
                return WriteLayout(state, notices, style);
            case { Phase: NativePhase.Summary }:
                _screen.Shows(state.Count + 1);
                return parts.Finish(NativeTranslationAccess.Summary, _text.Finish(state.Sentences), notices, null,
                [
                    style.Button(NativeTranslationAccess.Continue, _text.More(NativeTranslationPresenter.SentenceCount), () => Fire(_presenter.ContinueAsync), fullWidth: true),
                    _screen.Pair(style, style.Button(NativeTranslationAccess.Done, _text["Cloze_Finish"], _host.Exit, AppButtonRole.Secondary, fullWidth: true),
                        style.Button(NativeTranslationAccess.Repeat, _text.Again(state.Count), () => Fire(_presenter.RepeatAsync), AppButtonRole.Secondary, fullWidth: true)),
                ]);
        }
        var error = AppController.Text(state.ErrorKey ?? NativeTranslationText.NoSentences);
        return _screen.Plain(
            [.. notices, state.Phase == NativePhase.Empty ? style.Text(NativeTranslationAccess.Empty, error, TextRole.Title2, heading: true)
                : style.InlineMessage(NativeTranslationAccess.Error, error, NativeMessageKind.Error, AppController.Text, compact: true)],
            [style.Button(NativeTranslationAccess.EmptyBack, AppController.Text(NativeTranslationText.GoBack), _host.Exit, fullWidth: true)]);
    }

    /// <summary>What will be needed, before the first sentence.</summary>
    private Element StartLayout(NativeTranslationState state, List<Element> notices, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        List<Element> message = [ActivityScreen.Message(NativeTranslationAccess.Intro, _text.Start(state.Count, Target), two, style)];
        if (state.IntroResourceTitle.Length > 0)
            message.Add(ActivityScreen.Under(NativeTranslationAccess.IntroResource, $"{AppController.Text(NativeTranslationText.IntroResource)} {state.IntroResourceTitle}", two, style));
        var rows = new List<Element>();
        if (!state.IntroVocabulary.IsDefaultOrEmpty)
        {
            const string id = NativeTranslationAccess.IntroVocabulary;
            rows.Add(ActivityScreen.Group(id, _text["Translation_WordsNeeded"], style));
            rows.Add(new VGrid(id + ".grid")
            {
                Columns = ActivityScreen.Stacks(style) ? 1 : 2,
                Spacing = 12,
                RowSpacing = 10,
                Children = [.. state.IntroVocabulary.Select((word, at) => new VStack($"{id}.{at}")
                {
                    Spacing = 0,
                    Alignment = HorizontalAlignment.Leading,
                    Children =
                    [
                        style.Sized($"{id}.{at}.word", word.Target, 20 * style.TextScale, 600, speechLanguage: Speech).FixedSize(false, true),
                        ActivityScreen.Small($"{id}.{at}.meaning", word.Native, style),
                    ],
                }.Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading).AccessibilityElement(AccessibilityChildBehavior.Combine))],
            });
        }
        if (!state.IntroGrammar.IsDefaultOrEmpty)
        {
            const string id = NativeTranslationAccess.IntroGrammar;
            rows.Add(ActivityScreen.Group(id, _text["Translation_GrammarToUse"], style));
            rows.AddRange(state.IntroGrammar.Select((line, at) => style.Sized($"{id}.{at}", line, 18 * style.TextScale).FixedSize(false, true)));
        }
        return _screen.Chapter(new(AppController.Text(NativeTranslationText.Title), message,
            [ActivityScreen.ChapterButton(NativeTranslationAccess.Start, AppController.Text(NativeTranslationText.Start), () => Fire(_presenter.StartAsync), style)]), notices, rows, [], [], style, lists: true);
    }

    private Element Progress(NativeTranslationState state, bool tight, AppStyle style) =>
        RoundParts.Progress(NativeTranslationAccess.Progress, state.Marks, _text.Progress(state.Index + 1, state.Count), tight, style);

    private Element WriteLayout(NativeTranslationState state, List<Element> notices, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var tight = _screen.IsShort(style);
        _screen.Typing(NativeTranslationAccess.Answer, state.Index + 1, style);
        List<Element> top = [.. notices, Progress(state, tight, style)];
        if (!tight)
            top.Add(ActivityScreen.Small(NativeTranslationAccess.Instruction, _text.Instruction(state.ShowsBlocks, Target), style));
        var prompt = style.Sized(NativeTranslationAccess.Prompt, state.Prompt, (two ? 30 : tight ? 22 : 26) * Math.Min(style.TextScale, tight ? 1.3 : 3), 600).FixedSize(false, true);
        var width = _screen.AnswerWidth(style);
        List<Element> answer = [_line.Draw(_text.Sentence.Format("DailyReview_YourSentence", Target), Speech, wraps: true, enabled: !state.IsGrading, two ? 38 : 28, width, style)];
        if (state.ShowsBlocks)
            answer.Add(WordChips.Draw(NativeTranslationAccess.Blocks, state.Tiles.Select(tile => new WordChip(tile.AccessibilityId, tile.Text,
                tile.Used ? _text.Sentence.Format("Translation_TileUsed", tile.Text) : tile.Text, () => Fire(token => _presenter.UseBlockAsync(tile.Index, token)), tile.Used)),
                two ? 24 : 21, width, !state.IsGrading, Speech, style).Padding(new EdgeInsets(12, 0, 0, 0)));
        return _screen.Practice(top, [prompt], answer, [], Buttons(state, style), style);
    }

    private Element[] Buttons(NativeTranslationState state, AppStyle style)
    {
        if (state.IsGrading)
            return [ActivityParts.BusyButton(NativeTranslationAccess.Grade, _text["DailyReview_Grading"], style)];
        Element Skip() => style.Button(NativeTranslationAccess.Skip, _text["Translation_Skip"], () => Fire(_presenter.SkipAsync), AppButtonRole.Secondary, fullWidth: true);
        var check = style.Button(NativeTranslationAccess.Grade, _text["DailyReview_Check"], Grade, enabled: state.CanGrade, fullWidth: true, customAvailability: true);
        // Checking failed: it can be tried again or passed.
        if (state.GradeFailed && state.CanGrade)
            return [_screen.UnderLine(style, Skip(), check)];
        var main = state.CanSkip ? Skip() : check;
        return state.Blocks.IsDefaultOrEmpty ? [main]
            : [_screen.UnderLine(style, style.Button(NativeTranslationAccess.ModeToggle, _text[state.BlocksMode ? "Cloze_TypeInstead" : "Translation_UseTiles"],
                () => Fire(_presenter.ToggleInputModeAsync), AppButtonRole.Secondary, fullWidth: true), main)];
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
