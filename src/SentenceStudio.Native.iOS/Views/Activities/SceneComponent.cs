using System.Globalization;
using System.Runtime.CompilerServices;
using Foundation;
using ImageIO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;
using SentenceStudio.Shared.Reading;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>
/// Describe a Scene, in the screen the activities share: the whole picture, then the picture beside the
/// sentence and beside its feedback, and a finish before the picture changes. Grading and saving are the presenter's.
/// </summary>
internal sealed partial class SceneComponent : Component, IActivityPage
{
    private readonly ActivityHost _host;
    private readonly ActivityWait _wait;
    private readonly NativeScenePresenter _presenter;
    private readonly SceneText _text = new(AppController.Text);
    private readonly Announcer _announcer = new();
    private readonly ActivityScreen _screen;
    private readonly TypingLine _line;
    // Image shapes by byte[] instance: the bytes are read once, not on every render.
    private readonly ConditionalWeakTable<byte[], StrongBox<double>> _aspects = new();
    private NativeSceneState _state = new(NativePhase.Loading);

    internal SceneComponent(ActivityHost host)
    {
        _host = host;
        _wait = new(host.Publish);
        _screen = new(host, new(NativeSceneAccess.Screen, NativeSceneAccess.Subject, NativeSceneAccess.Action, NativeSceneAccess.Title));
        _line = new(host, NativeSceneAccess.Input, () => _state.Draft, Typed, Grade);
        _presenter = host.Services.GetRequiredService<NativeScenePresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeSceneText.Title;

    Component IActivityPage.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => AppController.Text(key);

    private void OnStateChanged(NativeSceneState state)
    {
        _state = state;
        // The keyboard comes with each new line, and again after a sentence that could not be graded.
        _line.FocusFor(state is { IsWriting: true, IsGrading: false, Gallery: null } ? state.Number.ToString(CultureInfo.InvariantCulture) : null);
        if (state.Gallery is null)
            _pasting = false;
        _host.Publish();
    }

    // Commands do not take the controller's busy gate: grading and downloads take seconds and
    // must not disable Back.
    private void Fire(Func<CancellationToken, Task<NativeSceneState>> action) => _ = FireAsync(action);

    private async Task FireAsync(Func<CancellationToken, Task<NativeSceneState>> action)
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
            _host.Logger?.LogError(ex, "Describe a Scene action failed.");
            _state = _state with { Notices = [new(NativeMessageKind.Error, NativeText.UnexpectedError)] };
        }
        _host.Publish();
    }

    private void Grade()
    {
        if (_state.CanGrade)
            Fire(_presenter.GradeAsync);
    }

    private bool Typed(string text)
    {
        _presenter.SetDraft(text);
        _state = _presenter.State;
        return false;
    }

    private string Speech => ReadingText.PassageLanguageTag(_state.TargetLanguage, null) ?? string.Empty;
    private string Target => AppController.LanguageName(_state.TargetLanguage);

    protected override Element Body()
    {
        var style = _host.Style();
        // The root keys stay the same on every render; only what is in them changes.
        return new Sheet(NativeSceneAccess.Gallery + ".sheet")
        {
            Destination = _state is { Destination: NativeDestination.Activity, Gallery: { } gallery } ? Gallery(_state, gallery, style) : null,
            Detents = "fraction:0.9",
            DragIndicator = "hidden",
            Dismissed = reason =>
            {
                if (!DismissReason.ByApp(reason) && _state.Gallery is not null)
                    Fire(_presenter.CloseGalleryAsync);
            },
            Children = [_screen.Root(Layout(_state, style))],
        };
    }

    private Element Layout(NativeSceneState state, AppStyle style)
    {
        var parts = new SentenceParts(_screen, Speech, style);
        // With the gallery open its messages are in it.
        var notices = state.Gallery is null ? ActivityScreen.Notices(NativeSceneAccess.Notice, state.Notices, style) : [];
        var two = _screen.TwoPanes(style);
        switch (state)
        {
            case { Phase: NativePhase.Idle or NativePhase.Loading }:
                return _screen.WaitingPicture(NativeSceneAccess.Loading, Text(NativeSceneText.Loading), style);
            case { Phase: NativePhase.Ready, Image: { } image, Step: NativeSceneStep.Look }:
                return LookLayout(state, image, notices, style);
            case { Phase: NativePhase.Ready, Image: { } image, Feedback: { } feedback }:
                _screen.Shows(state.WrittenCount);
                var said = _text.Sentence.Feedback(feedback, Target);
                return parts.Feedback(NativeSceneAccess.Feedback, said, notices, Picture(image, _screen.SubjectWidth(style), _screen.SubjectHeight(style) * (two ? 0.5 : 0.3), style),
                [
                    _screen.Pair(style, style.Button(NativeSceneAccess.Finish, _text["Cloze_Finish"], () => Fire(_presenter.FinishAsync), AppButtonRole.Secondary, fullWidth: true),
                        style.Button(NativeSceneAccess.WriteAnother, _text["Sentence_WriteAnother"], () => Fire(_presenter.WriteAsync), fullWidth: true,
                            announcement: said.Spoken, announcementRequest: _announcer.Request(said.Spoken))),
                ]);
            case { Phase: NativePhase.Ready, Image: { } image }:
                return WriteLayout(state, image, notices, style);
            case { Phase: NativePhase.Summary }:
                _screen.Shows(state.WrittenCount + 1);
                return parts.Finish(NativeSceneAccess.Summary, _text.Finish(state.Sentences), notices,
                    state.Image is { } seen ? Picture(seen, _screen.SubjectWidth(style), two ? _screen.SubjectHeight(style) * 0.4 : 150, style) : null,
                    [_screen.Pair(style, style.Button(NativeSceneAccess.Done, _text["Cloze_Finish"], _host.Exit, AppButtonRole.Secondary, fullWidth: true),
                        style.Button(NativeSceneAccess.NextPicture, _text["Scene_NextPicture"], () => Fire(_presenter.NewSceneAsync), enabled: state.CanChangeScene, fullWidth: true, customAvailability: true))]);
            case { Phase: NativePhase.Empty }:
                return _screen.Plain([.. notices, style.Text(NativeSceneAccess.Empty, Text(NativeSceneText.NoSceneImages), TextRole.Title2, heading: true)],
                    [_screen.Pair(style, style.Button(NativeSceneAccess.EmptyBack, Text(NativeSceneText.GoBack), _host.Exit, AppButtonRole.Secondary, fullWidth: true),
                        style.Button(NativeSceneAccess.EmptyGallery, _text["Scene_YourPictures"], () => Fire(_presenter.OpenGalleryAsync), fullWidth: true))]);
        }
        return _screen.Plain([style.InlineMessage(NativeSceneAccess.Error, Text(state.ErrorKey ?? NativeSceneText.Unavailable), NativeMessageKind.Error, AppController.Text, compact: true)],
            [style.Button(NativeSceneAccess.EmptyBack, Text(NativeSceneText.GoBack), _host.Exit, fullWidth: true)]);
    }

    /// <summary>The whole picture, as large as it fits.</summary>
    private Element LookLayout(NativeSceneState state, NativeSceneImage image, List<Element> notices, AppStyle style)
    {
        var yours = style.Button(NativeSceneAccess.OpenGallery, _text["Scene_YourPictures"], () => Fire(_presenter.OpenGalleryAsync), AppButtonRole.Secondary, fullWidth: true);
        var another = style.Button(NativeSceneAccess.NewScene, _text["Scene_AnotherPicture"], () => Fire(_presenter.NewSceneAsync), AppButtonRole.Secondary, state.CanChangeScene, fullWidth: true, customAvailability: true);
        var write = style.Button(NativeSceneAccess.Write, _text["Scene_WriteASentence"], () => Fire(_presenter.WriteAsync), enabled: state.CanWrite, fullWidth: true, customAvailability: true);
        return _screen.Whole(notices, (width, height) => Picture(image, width, height - notices.Count * 60, style).Frame(maxWidth: double.PositiveInfinity, minHeight: height - notices.Count * 60),
            _screen.TwoPanes(style) ? [_screen.Pair(style, _screen.Pair(style, yours, another, ".pictures"), write)] : [_screen.Pair(style, yours, another), write], style);
    }

    private Element WriteLayout(NativeSceneState state, NativeSceneImage image, List<Element> notices, AppStyle style)
    {
        var two = _screen.TwoPanes(style);
        var tight = _screen.IsShort(style);
        _screen.Typing(NativeSceneAccess.Input, state.Number, style);
        var asked = _text.Sentence.Format("DailyReview_YourSentence", Target);
        List<Element> over = [];
        if (!tight)
            over.AddRange(
            [
                ActivityScreen.Small(NativeSceneAccess.Progress, _text.Progress(state.Number), style),
                style.Sized(NativeSceneAccess.Write + ".title", _text["Scene_WriteWhatYouSee"], (two ? 26 : 21) * style.TextScale, 600),
            ]);
        var picture = Picture(image, _screen.SubjectWidth(style), _screen.SubjectHeight(style) * (two ? 0.95 : tight ? 0.45 : 0.5), style);
        List<Element> answer = [_line.Draw(asked, Speech, wraps: true, enabled: !state.IsGrading, two ? 34 : 27, _screen.AnswerWidth(style), style)];
        var check = state.IsGrading ? ActivityParts.BusyButton(NativeSceneAccess.Grade, _text["DailyReview_Grading"], style)
            : (Element)style.Button(NativeSceneAccess.Grade, _text["DailyReview_Check"], Grade, enabled: state.CanGrade, fullWidth: true, customAvailability: true);
        return _screen.Practice([], two ? [picture] : [.. notices, picture], answer, [], [state.IsGrading ? check
            : _screen.UnderLine(style, style.Button(NativeSceneAccess.LookCloser, _text["Scene_LookCloser"], () => Fire(_presenter.LookCloserAsync), AppButtonRole.Secondary, fullWidth: true), check)],
            style, two ? [.. notices, .. over] : over, halves: true);
    }

    /// <summary>The picture, whole, no larger than the room it is given. Its name does not say what is in it: that is the answer.</summary>
    private Element Picture(NativeSceneImage image, double width, double height, AppStyle style)
    {
        if (image is { Load: NativeSceneImageLoad.Loaded, Bytes: { } bytes })
        {
            var ratio = _aspects.GetValue(bytes, data => new StrongBox<double>(AspectRatio(data))).Value;
            if (ratio <= 0)
                ratio = 4 / 3.0;
            var (wide, high) = width / ratio <= height ? (width, width / ratio) : (height * ratio, height);
            return new ByteImage(NativeSceneAccess.Image) { Data = bytes, ContentMode = "fit", Height = Math.Max(60, high), Label = _text["Scene_PictureToDescribe"] }
                // No fixed width: it would hold a pane open that is to become narrower.
                .Frame(maxWidth: Math.Max(60, wide)).ClipShape(Shape.RoundedRectangle(8));
        }
        return image.Load == NativeSceneImageLoad.Failed
            ? style.InlineMessage(NativeSceneAccess.ImageFailed, Text(NativeSceneText.ImageFailed), NativeMessageKind.Warning, AppController.Text, compact: true)
            : new Progress(NativeSceneAccess.ImageLoading) { Title = string.Empty, AccessibilityText = Text(NativeSceneText.Loading) }.Frame(maxWidth: double.PositiveInfinity, minHeight: 120);
    }

    // Width over height from the image header (ImageIO, no UIKit), with the EXIF orientation.
    private static double AspectRatio(byte[] data)
    {
        try
        {
            using var source = CGImageSource.FromData(NSData.FromArray(data));
            var properties = source?.GetProperties(0);
            if (properties?.PixelWidth is not { } width || properties.PixelHeight is not { } height
                || width <= 0 || height <= 0)
                return 0;
            var rotated = properties.Orientation is CoreImage.CIImageOrientation.LeftTop
                or CoreImage.CIImageOrientation.RightTop or CoreImage.CIImageOrientation.RightBottom
                or CoreImage.CIImageOrientation.LeftBottom;
            return rotated ? (double)height / width : (double)width / height;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
