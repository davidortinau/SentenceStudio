using AndroidX.Compose;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Android;

/// <summary>
/// Describe a Scene (iOS SceneComponent), on the screen the activities share: the whole picture, then the
/// picture beside the sentence and beside its feedback, and a finish before the picture changes. Grading and
/// saving are the presenter's.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private static readonly ActivityScreenIds SceneScreen = new(NativeSceneAccess.Screen, NativeSceneAccess.Subject, NativeSceneAccess.Action);

    private static readonly SceneText SceneWords = new(Localize);

    private readonly LineDraft _sceneLine = new();

    private NativeScenePresenter? _scene;

    internal NativeSceneState Scene { get; private set; } = new(NativePhase.Loading);

    private async Task OpenSceneAsync(NativeActivityLaunch launch, CancellationToken cancellationToken)
    {
        if (ActivityServices is not { } services)
            return;
        var presenter = services.GetRequiredService<NativeScenePresenter>();
        presenter.StateChanged += OnSceneChanged;
        _scene = presenter;
        Publish(() =>
        {
            Scene = new(NativePhase.Loading);
            _sceneLine.Clear();
            _sceneLink.Clear();
            _scenePasting = false;
        });
        await presenter.OpenAsync(launch, cancellationToken);
        Publish(() => ShowScene(presenter));
    }

    private async Task ExitSceneAsync(CancellationToken cancellationToken)
    {
        if (_scene is { } presenter)
            await presenter.ExitAsync(cancellationToken);
    }

    private void ReleaseScene()
    {
        if (_scene is { } presenter)
        {
            presenter.StateChanged -= OnSceneChanged;
            presenter.Dispose();
        }
        _scene = null;
        ClearSceneBitmaps();
    }

    private void OnSceneChanged(NativeSceneState state)
    {
        if (_scene is { } presenter)
            Publish(() => ShowScene(presenter));
    }

    /// <summary>The presenter's state as it is now: a published one can be older than what was typed since. The one it leaves with is not drawn.</summary>
    private void ShowScene(NativeScenePresenter presenter)
    {
        if (!ReferenceEquals(_scene, presenter) || presenter.State is not { Destination: NativeDestination.Activity } state)
            return;
        Scene = state;
        _sceneLine.Follow(state.Draft);
        // The presenter empties the link once its picture is added.
        _sceneLink.Follow(state.Gallery?.NewImageUrl ?? string.Empty);
        if (state.Gallery is null)
            _scenePasting = false;
    }

    private void SceneCommand(Func<NativeScenePresenter, CancellationToken, Task> command)
    {
        if (_scene is not { } presenter)
            return;
        presenter.SetDraft(_sceneLine.Give());
        presenter.SetNewImageUrl(_sceneLink.Give());
        _ = RunActivityAsync(token => command(presenter, token), () => ShowScene(presenter));
    }

    private void GradeScene() => SceneCommand((scene, token) => scene.GradeAsync(token));

    // ---- The screen ---------------------------------------------------------------------------

    private ComposableNode RenderScene(AndroidVisualPalette palette)
    {
        var state = Scene;
        var page = RenderActivityScreen(SceneScreen, ScreenHeader(Localize(NativeSceneText.Title), palette, back: true, backAutomationId: NativeSceneAccess.Back),
            two => ScenePage(state, two, palette), state.IsWriting, $"{state.Phase}:{state.Step}:{state.WrittenCount}:{state.Image?.Id}", palette);
        return state.Gallery is { } gallery ? new Box { Modifier.FillMaxSize(), page, SceneGallerySheet(gallery, state, palette) } : new Box { Modifier.FillMaxSize(), page };
    }

    private ActivityPage ScenePage(NativeSceneState state, bool two, AndroidVisualPalette palette)
    {
        // With the gallery open its messages are in it.
        var notices = state.Gallery is null ? ActivityNotices(NativeSceneAccess.Notice, state.Notices, palette) : [];
        switch (state)
        {
            case { Phase: NativePhase.Idle or NativePhase.Loading }:
                return SceneWaitingPage(two, palette);
            case { Phase: NativePhase.Ready, Image: { } image, Step: NativeSceneStep.Look }:
                return SceneLookPage(state, image, notices, two, palette);
            case { Phase: NativePhase.Ready, Image: { } image, Feedback: { } feedback }:
                return SentenceFeedbackPage(NativeSceneAccess.Feedback, SceneWords.Sentence.Feedback(feedback, LanguageName(state.TargetLanguage)), notices,
                    (width, height) => ScenePicture(image, width, height, palette),
                    ActivityPair(SceneScreen, Action(SceneWords["Cloze_Finish"], NativeSceneAccess.Finish, () => SceneCommand((scene, token) => scene.FinishAsync(token)), state.CanFinish, primary: false),
                        Action(SceneWords["Sentence_WriteAnother"], NativeSceneAccess.WriteAnother, () => SceneCommand((scene, token) => scene.WriteAsync(token)), true)), two, palette);
            case { Phase: NativePhase.Ready, Image: { } image }:
                return SceneLinePage(state, image, notices, two, palette);
            case { Phase: NativePhase.Summary }:
                return SentenceFinishPage(NativeSceneAccess.Summary, NativeSceneAccess.Title, SceneWords.Finish(state.Sentences), notices,
                    state.Image is { } seen ? (width, height) => ScenePicture(seen, width, height, palette) : null,
                    ActivityPair(SceneScreen, Action(SceneWords["Cloze_Finish"], NativeSceneAccess.Done, ExitActivity, !Busy.Value, primary: false),
                        Action(SceneWords["Scene_NextPicture"], NativeSceneAccess.NextPicture, () => SceneCommand((scene, token) => scene.NewSceneAsync(token)), state.CanChangeScene)), two, palette);
            case { Phase: NativePhase.Empty }:
                return ActivityStopped(NativeSceneAccess.Empty, empty: true, Localize(NativeSceneText.NoSceneImages), notices,
                    ActivityPair(SceneScreen, Action(Localize(NativeSceneText.GoBack), NativeSceneAccess.EmptyBack, ExitActivity, !Busy.Value, primary: false),
                        Action(SceneWords["Scene_YourPictures"], NativeSceneAccess.EmptyGallery, () => SceneCommand((scene, token) => scene.OpenGalleryAsync(token)), true)), palette);
        }
        return ActivityStopped(NativeSceneAccess.Error, empty: false, Localize(state.ErrorKey ?? NativeSceneText.Unavailable), [],
            [Action(Localize(NativeSceneText.GoBack), NativeSceneAccess.EmptyBack, ExitActivity, !Busy.Value)], palette);
    }

    /// <summary>The wait for the picture, with the room it will have and its buttons' places.</summary>
    private ActivityPage SceneWaitingPage(bool two, AndroidVisualPalette palette)
    {
        const string id = NativeSceneAccess.Loading;
        var said = WaitSaid(id, Localize(NativeSceneText.Loading), palette, large: two);
        ComposableNode Picture(ActivityRoom room, double over) =>
            WaitBlock(id + ".picture", (int)Math.Max(80, room.Height - 32 - over), palette, AndroidVisualTheme.ControlRadius);
        var (first, second, main) = (KeptButton(id + ".0"), KeptButton(id + ".1"), KeptButton(id + ".2"));
        if (WindowPosture.IsHalfOpen)
            return new(room => new([], [Picture(room, 0)], []), _ => new([said], [], []), [.. ActivityPair(SceneScreen, first, second, ".pictures"), main]);
        var over = ActivityDp(two ? 22 : 19) * 1.25 + ActivityDp(ActivityLabelSize) * 1.25 + 16;
        return new(room => new([said], [Picture(room, over)], []), null,
            two ? ActivityPair(SceneScreen, first, main) : [.. ActivityPair(SceneScreen, first, second, ".pictures"), main], Whole: true);
    }

    /// <summary>The whole picture, as large as it fits: over the buttons, or on the other side of a fold from them.</summary>
    private ActivityPage SceneLookPage(NativeSceneState state, NativeSceneImage image, List<ComposableNode> notices, bool two, AndroidVisualPalette palette)
    {
        var yours = Action(SceneWords["Scene_YourPictures"], NativeSceneAccess.OpenGallery, () => SceneCommand((scene, token) => scene.OpenGalleryAsync(token)), true, primary: false);
        var another = Action(SceneWords["Scene_AnotherPicture"], NativeSceneAccess.NewScene, () => SceneCommand((scene, token) => scene.NewSceneAsync(token)), state.CanChangeScene, primary: false);
        var write = Action(SceneWords["Scene_WriteASentence"], NativeSceneAccess.Write, () => SceneCommand((scene, token) => scene.WriteAsync(token)), state.CanWrite);
        // A message over the picture takes its room from it.
        ActivityGroups Picture(ActivityRoom room, List<ComposableNode> over) => new(over, [ScenePicture(image, room.Width, room.Height - 32 - over.Count * 72, palette)], []);
        if (WindowPosture.IsHalfOpen)
            return new(room => Picture(room, []), _ => new(notices, [], []), [.. ActivityPair(SceneScreen, yours, another, ".pictures"), write]);
        if (!two)
            return new(room => Picture(room, notices), null, [.. ActivityPair(SceneScreen, yours, another, ".pictures"), write], Whole: true);
        var pictures = new Row(Arrangement.SpacedBy(12)) { Modifier.FillMaxWidth(), new Box { Modifier.Weight(1f), yours }, new Box { Modifier.Weight(1f), another } };
        return new(room => Picture(room, notices), null, ActivityPair(SceneScreen, pictures, write), Whole: true);
    }

    private ActivityPage SceneLinePage(NativeSceneState state, NativeSceneImage image, List<ComposableNode> notices, bool two, AndroidVisualPalette palette)
    {
        var asked = SceneWords.Sentence.Format("DailyReview_YourSentence", LanguageName(state.TargetLanguage));
        var buttons = FollowingButtons(() => SceneButtons(state with { Draft = _sceneLine.Text }, alone: false));
        ComposableNode Line(double dp) => TypingLine(NativeSceneAccess.Input, asked, $"{state.Number}", _sceneLine.Field, wraps: true, again: false,
            enabled: !state.IsGrading, dp, () => _scene?.SetDraft(_sceneLine.Give()), GradeScene, palette);
        List<ComposableNode> over = [ActivitySmall(NativeSceneAccess.Progress, SceneWords.Progress(state.Number), palette),
            ActivityTitle(NativeSceneAccess.Write + ".title", SceneWords["Scene_WriteWhatYouSee"], two ? 26 : 21, palette.Text)];
        if (two)
        {
            var flat = NativeAdaptiveLayout.ActivityIsShort(WindowHeightDp, WindowFontScale);
            return new(room => new([], [ScenePicture(image, room.Width, room.Height - (flat ? 8 : 32), palette)], []),
                room => new(flat ? notices : [.. notices, .. over], flat ? FlatAnswer(NativeSceneAccess.Input, null, room, buttons, oneButton: false, Line, palette) : [Line(SentenceDp(34))], []),
                flat ? [] : buttons, Flat: flat, Halves: true);
        }
        return new(room =>
        {
            // Over the keyboard the picture gets smaller, and what is asked goes: the line and Check stay in view.
            var tight = room.Height < ShortActivity * WindowFontScale;
            var picture = ScenePicture(image, room.Width, room.Height * (tight ? 0.45 : 0.5), palette);
            return new(tight ? [.. notices, picture] : [.. notices, picture, .. over], [Line(SentenceDp(27))], []);
        }, null, buttons, Flat: true, Main: FollowingButtons(() => SceneButtons(state with { Draft = _sceneLine.Text }, alone: true)));
    }

    /// <param name="alone">There is room for the main one only.</param>
    private List<ComposableNode> SceneButtons(NativeSceneState state, bool alone)
    {
        if (state.IsGrading)
            return [BusyAction(NativeSceneAccess.Grade, SceneWords["DailyReview_Grading"])];
        var check = Action(SceneWords["DailyReview_Check"], NativeSceneAccess.Grade, GradeScene, state.CanGrade);
        return alone ? [check] : ActivityPair(SceneScreen, Action(SceneWords["Scene_LookCloser"], NativeSceneAccess.LookCloser, () => SceneCommand((scene, token) => scene.LookCloserAsync(token)), true, primary: false), check);
    }
}
