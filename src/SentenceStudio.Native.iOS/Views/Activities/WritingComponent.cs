using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Reading;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// Writing, in the screen the activities share: words to use on one side and the sentence on the other,
/// then its feedback, and after three a finish with all of them. Grading and saving are the presenter's.
/// </summary>
internal sealed class WritingComponent : Component, IActivityPage, IActivityPractice
{
    private const double RoomForFrom = 300;

    private readonly ActivityHost _host;
    private readonly NativeWritingPresenter _presenter;
    private readonly WritingText _text = new(AppController.Text);
    private readonly Announcer _announcer = new();
    private readonly ActivityScreen _screen;
    private readonly TypingLine _line;
    private NativeWritingState _state = new(NativePhase.Loading);

    internal WritingComponent(ActivityHost host)
    {
        _host = host;
        _screen = new(host, new(NativeWritingAccess.Screen, NativeWritingAccess.Subject, NativeWritingAccess.Action, NativeWritingAccess.Title));
        _line = new(host, NativeWritingAccess.Input, () => _state.Draft, Typed, Grade);
        _presenter = host.Services.GetRequiredService<NativeWritingPresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeWritingText.Title;

    public bool IsEmpty => _state.Phase == NativePhase.Empty;

    Component IActivityPage.Component => this;

    public bool HasPracticed => _state.GradedCount > 0;

    public bool IsRoundOver => _state.Phase == NativePhase.Summary;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private void OnStateChanged(NativeWritingState state)
    {
        _state = state;
        // The keyboard comes with each new line, and again after a sentence that could not be graded.
        _line.FocusFor(state is { IsWriting: true, IsGrading: false } ? state.Number.ToString() : null);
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
            _host.Logger?.LogError(ex, "Writing action failed.");
            _state = _state with { Notices = [new(NativeMessageKind.Error, NativeText.UnexpectedError)] };
        }
        _host.Publish();
    }

    private void Grade()
    {
        if (_state.CanGrade)
            Fire(_presenter.GradeAsync);
    }

    /// <summary>Takes what was typed. It is drawn again when the meaning under it is no longer the sentence's.</summary>
    private bool Typed(string text)
    {
        var said = _state.Meaning;
        _presenter.SetDraft(text);
        _state = _presenter.State;
        return !ReferenceEquals(said, _state.Meaning);
    }

    private string Speech => ReadingText.PassageLanguageTag(_state.TargetLanguage, null) ?? string.Empty;
    private string Target => AppController.LanguageName(_state.TargetLanguage);

    protected override Element Body() => _screen.Root(Layout(_state, _host.Style()));

    private Element Layout(NativeWritingState state, AppStyle style)
    {
        var parts = new SentenceParts(_screen, Speech, style);
        var notices = ActivityScreen.Notices(NativeWritingAccess.Notice, state.Notices, style);
        switch (state)
        {
            case { Phase: NativePhase.Idle or NativePhase.Loading }:
                return _screen.Waiting(NativeWritingAccess.Loading, AppController.Text(NativeWritingText.Loading), style, ActivityAsks.Words);
            case { Phase: NativePhase.Ready, Feedback: { } feedback }:
                _screen.Shows(state.GradedCount);
                var said = _text.Sentence.Feedback(feedback, Target);
                var another = style.Button(NativeWritingAccess.WriteAnother, _text["Sentence_WriteAnother"], () => Fire(_presenter.WriteAnotherAsync), fullWidth: true,
                    announcement: said.Spoken, announcementRequest: _announcer.Request(said.Spoken));
                return parts.Feedback(NativeWritingAccess.Feedback, said, [.. notices, Progress(state, false, style)], null,
                    [state.CanEndSession ? _screen.Pair(style, Finish(style), another) : another]);
            case { Phase: NativePhase.Ready }:
                return WriteLayout(state, notices, style);
            case { Phase: NativePhase.Summary }:
                _screen.Shows(state.GradedCount + 1);
                return parts.Finish(NativeWritingAccess.Summary, _text.Finish(state.Sentences), notices, null,
                    [_screen.Pair(style, style.Button(NativeWritingAccess.Done, _text["Cloze_Finish"], _host.Exit, AppButtonRole.Secondary, fullWidth: true),
                        style.Button(NativeWritingAccess.Continue, _text["Writing_KeepWriting"], () => Fire(_presenter.ContinueAsync), enabled: state.CanContinue, fullWidth: true, customAvailability: true))]);
        }
        var error = AppController.Text(state.ErrorKey ?? NativeWritingText.NoVocabulary);
        return _screen.Plain(
            [.. notices, state.Phase == NativePhase.Empty ? style.Text(NativeWritingAccess.Empty, error, TextRole.Title2, heading: true)
                : style.InlineMessage(NativeWritingAccess.Error, error, NativeMessageKind.Error, AppController.Text, compact: true)],
            [style.Button(NativeWritingAccess.EmptyBack, AppController.Text(NativeWritingText.GoBack), _host.Exit, fullWidth: true)]);
    }

    private Element Progress(NativeWritingState state, bool tight, AppStyle style) =>
        RoundParts.Progress(NativeWritingAccess.Progress, state.Marks, _text.Progress(state.Number), tight, style);

    private Element Finish(AppStyle style) =>
        style.Button(NativeWritingAccess.EndSession, _text["Cloze_Finish"], () => Fire(_presenter.EndSessionAsync), AppButtonRole.Secondary, fullWidth: true);

    private Element WriteLayout(NativeWritingState state, List<Element> notices, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var tight = _screen.IsShort(style);
        _screen.Typing(NativeWritingAccess.Input, state.Number, style);
        List<Element> top = [.. notices, Progress(state, tight, style)];
        top.Add(style.Sized(NativeWritingAccess.ChooseVocab, _text[tight ? "Writing_AskShort" : "Writing_Ask"], (two ? 26 : tight ? 19 : 21) * Math.Min(style.TextScale, tight ? 1.3 : 3), 600));
        // Over the keyboard of a phone there is room for it; over that of a low window there is not.
        if ((!tight || _screen.SubjectHeight(style) >= RoomForFrom * style.TextScale) && _text.From(state.From) is { } from)
            top.Add(ActivityScreen.Small(NativeWritingAccess.From, from, style));
        var chips = (state.Blocks.IsDefault ? [] : state.Blocks).Select(block => new WordChip(block.AccessibilityId, block.Text, block.Text, () => Fire(token => _presenter.UseBlockAsync(block.Index, token)))).ToList();
        void Shuffle() => Fire(_presenter.ShuffleAsync);
        List<Element> about = [WordChips.Draw(NativeWritingAccess.Block + "s", chips, 20, _screen.SubjectWidth(style), !state.IsGrading, Speech, style)];
        Element other = ActivityScreen.Quiet(NativeWritingAccess.Shuffle, _text["Writing_OtherWords"], Shuffle, !state.IsGrading, style);
        if (!two)
            about.Add(other);
        var width = _screen.AnswerWidth(style);
        var asked = _text.Sentence.Format("DailyReview_YourSentence", Target);
        List<Element> answer = [];
        if (!tight)
            answer.Add(ActivityScreen.Small(NativeWritingAccess.Input + ".label", asked, style));
        answer.Add(_line.Draw(asked, Speech, wraps: true, enabled: !state.IsGrading, two ? 38 : 28, width, style));
        if (state.Meaning is { } meaning)
            answer.AddRange(
            [
                ActivityScreen.Small(NativeWritingAccess.Meaning + ".label", _text.Says(AppController.LanguageName(meaning.InTarget ? state.TargetLanguage : state.NativeLanguage)), style),
                style.Sized(NativeWritingAccess.Meaning, meaning.Text, (two ? 22 : 19) * style.TextScale, 600, speechLanguage: meaning.InTarget ? Speech : string.Empty).FixedSize(false, true),
            ]);
        return _screen.Practice(top, about, answer, two ? [other] : [], Buttons(state, style), style);
    }

    private Element[] Buttons(NativeWritingState state, AppStyle style)
    {
        var check = state.IsGrading ? ActivityParts.BusyButton(NativeWritingAccess.Grade, _text["DailyReview_Grading"], style)
            : (Element)style.Button(NativeWritingAccess.Grade, _text["DailyReview_Check"], Grade, enabled: state.CanGrade, fullWidth: true, customAvailability: true);
        if (state.Meaning is not null || state.IsGrading)
            return [check];
        // With nothing written there is nothing to see in the other language, and after three sentences there is a finish to go to.
        if (state.CanEndSession && string.IsNullOrWhiteSpace(state.Draft))
            return [_screen.UnderLine(style, Finish(style), check)];
        var see = _text.SeeIn(AppController.LanguageName(state.NativeLanguage));
        return [_screen.UnderLine(style, state.IsTranslating ? ActivityParts.BusyButton(NativeWritingAccess.Translate, see, style)
            : style.Button(NativeWritingAccess.Translate, see, () => Fire(_presenter.TranslateAsync), AppButtonRole.Secondary, state.CanTranslate, fullWidth: true, customAvailability: true), check)];
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
