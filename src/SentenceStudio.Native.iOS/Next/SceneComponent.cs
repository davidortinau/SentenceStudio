using System.Globalization;
using System.Runtime.CompilerServices;
using Foundation;
using ImageIO;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.SwiftUI.Next.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Next;

// The Describe a Scene page (source SceneScreen). The gallery button is in the navigation bar,
// the image and the results stack on a phone, the description bar is pinned above the bottom
// safe area, and the gallery is a sheet at 0.9 of the height with the system PhotosPicker.
internal sealed class SceneComponent : Component, INextActivity
{
    private const string KoreanSpeech = "ko-KR";
    private readonly NextActivityHost _host;
    private readonly NativeScenePresenter _presenter;
    private NativeSceneState _state = new(NativePhase.Loading);
    private bool _canGrade;
    private bool _canAdd;
    // C# owns the input focus: Grade ends editing, as the source does.
    private bool _inputFocused;
    // The released app shows no keyboard after Add, so Add ends editing of the URL field.
    private bool _urlFocused;
    // NativeMessage ids only grow, so a toast that closed never returns.
    private long _toastClosedId;
    // Image heights by byte[] instance: the bytes are decoded once, not on every render.
    private readonly ConditionalWeakTable<byte[], StrongBox<double>> _aspects = new();

    internal SceneComponent(NextActivityHost host)
    {
        _host = host;
        _presenter = host.Services.GetRequiredService<NativeScenePresenter>();
        _presenter.StateChanged += OnStateChanged;
    }

    public string TitleKey => NativeSceneText.Title;

    Component INextActivity.Component => this;

    public async Task OpenAsync(NativeActivityLaunch launch, CancellationToken cancellationToken) =>
        _state = await _presenter.OpenAsync(launch, cancellationToken);

    public async Task ExitAsync(CancellationToken cancellationToken) =>
        _state = await _presenter.ExitAsync(cancellationToken);

    private static string Text(string key) => NextApplicationController.Text(key);

    private void OnStateChanged(NativeSceneState state)
    {
        _state = state;
        _host.Publish();
    }

    // A change draws the page again, so the later clear from Add reaches the field.
    private void ChangeUrlFocus(bool focused)
    {
        if (_urlFocused == focused)
            return;
        _urlFocused = focused;
        _host.Publish();
    }

    // Commands do not take the controller's busy gate: grading and downloads take seconds and
    // must not disable Back (source SceneScreen.Fire).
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
            _host.Logger?.LogError(ex, "Next Describe a Scene action failed.");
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

    private void AddImageUrl()
    {
        _urlFocused = false;
        Fire(_presenter.AddImageUrlAsync);
    }

    protected override Element Body()
    {
        var state = _state;
        var style = _host.Style();
        var exited = state.Destination == NativeDestination.TodaysPlan;
        var items = new List<Element>();
        var ready = !exited && state.Phase == NativePhase.Ready && state.Image is not null;
        if (!exited)
        {
            if (state.Phase is NativePhase.Ready or NativePhase.Empty
                && Notices(state, style, "native.scene.page") is { } notices)
                items.Add(notices);
            switch (state.Phase)
            {
                case NativePhase.Idle:
                case NativePhase.Loading:
                    items.Add(new Progress(NativeSceneAccess.Loading) { Title = string.Empty,
                        AccessibilityText = Text(NativeSceneText.Loading) });
                    items.Add(style.Text("native.scene.loading.text", Text(NativeSceneText.Loading),
                        SourceTextRole.Body1, NextTextTone.Secondary));
                    break;
                case NativePhase.Ready when state.Image is not null:
                    // Source HStack with WithAdaptiveStack(768): side by side from 768 points.
                    var wide = style.ViewportWidth >= 768;
                    items.Add(new Surface("native.scene.columns")
                    {
                        Axis = wide ? "horizontal" : "vertical",
                        Spacing = 16,
                        FlexibleWidth = true,
                        Alignment = wide ? "top" : "leading",
                        FrameAlignment = "leading",
                        Children = [SceneImage(state, style, wide), Results(state, style)],
                    });
                    break;
                case NativePhase.Empty:
                    // Source empty state: message, Browse Gallery, Go Back.
                    items.Add(new Surface("native.scene.empty.frame")
                    {
                        FlexibleWidth = true,
                        FrameAlignment = "center",
                        Children = [style.Text(NativeSceneAccess.Empty, Text(NativeSceneText.NoSceneImages),
                            SourceTextRole.Body1, NextTextTone.Secondary)],
                    });
                    items.Add(new Surface("native.scene.empty.buttons")
                    {
                        Axis = "horizontal",
                        Spacing = 8,
                        FlexibleWidth = true,
                        FrameAlignment = "center",
                        Children =
                        [
                            style.Button(NativeSceneAccess.EmptyGallery, Text(NativeSceneText.BrowseGallery),
                                () => Fire(_presenter.OpenGalleryAsync)),
                            style.Button(NativeSceneAccess.EmptyBack, Text(NativeSceneText.GoBack), _host.Exit,
                                NextButtonRole.Secondary),
                        ],
                    });
                    break;
                default:
                    items.Add(style.Alert(NativeSceneAccess.Error, Text(state.ErrorKey ?? NativeSceneText.Unavailable),
                        NativeMessageKind.Error));
                    items.Add(style.Button(NativeSceneAccess.EmptyBack, Text(NativeSceneText.GoBack), _host.Exit,
                        NextButtonRole.Secondary));
                    break;
            }
        }
        var gutter = SourceUiLayout.PageGutter(style.ViewportWidth);
        var scroll = new Scroll(NativeSceneAccess.Screen)
        {
            TitleDisplayMode = "inline",
            TabBarHidden = true,
            // Return grades (source OnSubmit).
            Title = Text(NativeSceneText.Title),
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new Surface("native.scene.content")
                {
                    Spacing = SourceUiLayout.PageGap,
                    FlexibleWidth = true,
                    FrameAlignment = "leading",
                    Alignment = "leading",
                    PaddingTop = 16,
                    PaddingLeading = gutter,
                    PaddingTrailing = gutter,
                    PaddingBottom = 16,
                    Children = [.. items],
                },
            ],
        };
        var inset = new AppBottomInset("native.scene.inset")
        {
            Spacing = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = ready ? [NextActivityParts.ClearsFocus(scroll, ClearFocus), InputBar(state, style, gutter)] : [NextActivityParts.ClearsFocus(scroll, ClearFocus)],
        };
        // Source PageHeader ToolbarActions: the gallery icon, titled so a toolbar out of room
        // lists it in its "More" menu. Shown in Ready and Empty only.
        var toolbar = new List<Element> { inset };
        if (!exited && state.Phase is NativePhase.Ready or NativePhase.Empty)
            toolbar.Add(new ToolbarItem("native.scene.toolbar.gallery")
            {
                Placement = "primaryAction",
                Children =
                [
                    new ActionButton(NativeSceneAccess.OpenGallery)
                    {
                        Title = Text(NativeSceneText.ImageGallery),
                        Symbol = "photo.on.rectangle.angled",
                        Action = () => Fire(_presenter.OpenGalleryAsync),
                    },
                ],
            });
        var page = new Toolbar("native.scene.toolbar") { Children = [.. toolbar] };
        // The root keys stay the same on every render; only the sheet and the toast change.
        return new Sheet(NativeSceneAccess.Gallery + ".sheet")
        {
            Destination = !exited && state.Gallery is { } gallery ? Gallery(state, gallery, style) : null,
            Detents = "fraction:0.9",
            // Source Views.Sheet: no drag indicator.
            DragIndicator = "hidden",
            Dismissed = reason =>
            {
                if (!NextPresentation.ByApp(reason) && _state.Gallery is not null)
                    Fire(_presenter.CloseGalleryAsync);
            },
            Children = [WithToast(state, style, page)],
        };
    }

    // Source scene toast (IActivityScreen.Toast): the newest success or info notice over the top
    // of the page in the theme's alert colours, until its timer or a tap closes it.
    private Element WithToast(NativeSceneState state, NextStyle style, Element page)
    {
        var toast = NativeMessages.LatestToast(state.Notices) is { } latest && latest.Id > _toastClosedId
            ? latest : null;
        return style.MessageToast("native.scene.toast", toast, id =>
        {
            if (id <= _toastClosedId)
                return;
            _toastClosedId = id;
            _host.Publish();
        }, page);
    }

    // Source MessageBanners: errors and warnings on their alert surfaces with one Dismiss.
    private Element? Notices(NativeSceneState state, NextStyle style, string prefix) =>
        NextActivityParts.Banners(prefix + ".notices", NativeSceneAccess.Notice, NativeMessages.Banners(state.Notices),
            style, () => Fire(_presenter.DismissNoticesAsync), NativeSceneAccess.DismissNotices,
            Text(NativeSceneText.Dismiss));

    // Source scene image card: the image at most 400 high (object-fit contain), padded 8.
    private Surface SceneImage(NativeSceneState state, NextStyle style, bool wide)
    {
        var image = state.Image!;
        Element content = image.Load switch
        {
            NativeSceneImageLoad.Loaded when image.Bytes is { } bytes => new ByteImage(NativeSceneAccess.Image)
            {
                Data = bytes,
                ContentMode = "fit",
                Height = ImageHeight(bytes, ImageWidth(style, wide)),
                Label = Text(NativeSceneText.SceneImage),
            },
            // Source VStack(...).WithMinimumHeight(160) inside the 8-padded card: the released app
            // draws the whole card 160 high with the content leading (measured: card 378x160, text x=20).
            NativeSceneImageLoad.Failed => new Surface(NativeSceneAccess.ImageFailed)
            {
                Spacing = 8,
                MinHeight = 160 - 2 * 8,
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Alignment = "leading",
                Children =
                [
                    NextStyle.Glyph(NativeSceneAccess.ImageFailed + ".symbol", "photo", AppColors.Text, imageScale: NextStyle.SourceImageScale),
                    style.Text(NativeSceneAccess.ImageFailed + ".text", Text(NativeSceneText.ImageFailed),
                        SourceTextRole.Body2, NextTextTone.Secondary),
                ],
            },
            _ => new Surface(NativeSceneAccess.ImageLoading)
            {
                MinHeight = 160,
                FrameAlignment = "center",
                Children = [new Progress(NativeSceneAccess.ImageLoading + ".spinner") { Title = string.Empty, AccessibilityText = Text(NativeSceneText.Loading) }],
            },
        };
        return style.Card("native.scene.image.card",
        [
            new Surface("native.scene.image.frame")
            {
                FlexibleWidth = true,
                FrameAlignment = "center",
                Children = [content],
            },
        ], padding: 8);
    }

    // The card's inner width: the page less its gutters and the card's 8-point padding; from
    // 768 points the image shares the row with the results.
    private static double ImageWidth(NextStyle style, bool wide)
    {
        var width = style.ViewportWidth - 2 * SourceUiLayout.PageGutter(style.ViewportWidth);
        if (wide)
            width = (width - 16) / 2;
        return Math.Max(1, width - 16);
    }

    // Source ImageFromBytes(bytes, label, 400): the image fits the width, no higher than 400.
    // ByteImage takes a fixed height, so the height is the image's own at that width, capped.
    private double ImageHeight(byte[] bytes, double width)
    {
        var ratio = _aspects.GetValue(bytes, data => new StrongBox<double>(AspectRatio(data))).Value;
        return ratio > 0 ? Math.Min(400, width / ratio) : 400;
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

    private Surface Results(NativeSceneState state, NextStyle style)
    {
        var rows = new List<Element>
        {
            style.Text("native.scene.results.title", Text(NativeSceneText.Results), SourceTextRole.Title3,
                heading: true),
        };
        if (state.Results.IsDefaultOrEmpty)
            rows.Add(style.Text(NativeSceneAccess.ResultsEmpty, Text(NativeSceneText.SubmitDescription),
                SourceTextRole.Body2, NextTextTone.Secondary));
        else
            foreach (var result in state.Results)
                rows.Add(ResultCard(result, state.ExpandedIndex == result.Index, style));
        return new Surface(NativeSceneAccess.Results)
        {
            Spacing = 8,
            FlexibleWidth = true,
            Alignment = "leading",
            FrameAlignment = "leading",
            Children = [.. rows],
        };
    }

    // Source result card: answer, coloured accuracy badge, explanation, suggestion, More/Less.
    private Surface ResultCard(NativeSceneResult result, bool expanded, NextStyle style)
    {
        var id = result.AccessibilityId;
        var appearance = style.Appearance;
        var color = result.Accuracy >= 80 ? appearance.Success
            : result.Accuracy >= 50 ? appearance.Warning : appearance.Danger;
        var percent = $"{(int)result.Accuracy}%";
        var white = new SourceColorPair("#FFFFFF", "#FFFFFF");
        var answer = style.Text($"{id}.answer", result.Answer, SourceTextRole.Body1Strong,
            speechLanguage: KoreanSpeech);
        var rows = new List<Element>
        {
            new Surface($"{id}.top")
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Children =
                [
                    new Surface($"{id}.answer.frame")
                    {
                        FlexibleWidth = true,
                        FrameAlignment = "leading",
                        Alignment = "leading",
                        Children = [answer],
                    },
                    new Surface($"{id}.accuracy")
                    {
                        PaddingTop = 2,
                        PaddingBottom = 2,
                        PaddingLeading = 8,
                        PaddingTrailing = 8,
                        CornerRadius = appearance.BootstrapRadius,
                        FillLight = color.Light,
                        FillDark = color.Dark,
                        AccessibilityText = $"{Text("Common_Accuracy")} {percent}",
                        Children = [style.Text($"{id}.accuracy.text", percent, SourceTextRole.Badge, color: white)],
                    },
                ],
            },
        };
        if (!string.IsNullOrEmpty(result.AccuracyExplanation))
            rows.Add(style.Text($"{id}.explanation", result.AccuracyExplanation, SourceTextRole.Small,
                NextTextTone.Secondary));
        if (!string.IsNullOrEmpty(result.RecommendedSentence))
            rows.Add(new Surface($"{id}.suggested")
            {
                Axis = "horizontal",
                Spacing = 4,
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Children =
                [
                    NextStyle.Glyph($"{id}.suggested.symbol", "lightbulb", AppColors.Success, imageScale: NextStyle.SourceImageScale),
                    style.Text($"{id}.suggested.text", result.RecommendedSentence, SourceTextRole.Small,
                        NextTextTone.Success, speechLanguage: KoreanSpeech),
                ],
            });
        if (expanded)
        {
            var details = new List<Element>();
            if (result.Fluency > 0)
                details.Add(style.Text($"{id}.fluency",
                    $"{Text(NativeSceneText.Fluency)}: {(int)result.Fluency}%", SourceTextRole.Small,
                    NextTextTone.Secondary));
            if (!string.IsNullOrEmpty(result.FluencyExplanation))
                details.Add(style.Text($"{id}.fluency.explanation", result.FluencyExplanation,
                    SourceTextRole.Small, NextTextTone.Secondary));
            if (!string.IsNullOrEmpty(result.GrammarNotes))
                details.Add(new Surface($"{id}.grammar")
                {
                    Axis = "horizontal",
                    Spacing = 4,
                    Children =
                    [
                        NextStyle.Glyph($"{id}.grammar.symbol", "pencil", AppColors.Text, imageScale: NextStyle.SourceImageScale),
                        style.Text($"{id}.grammar.text", result.GrammarNotes, SourceTextRole.Small,
                            NextTextTone.Secondary),
                    ],
                });
            // Source Views.Divider(): the system divider colour.
            rows.Add(new Divider($"{id}.divider"));
            rows.Add(new Surface($"{id}.details")
            {
                Spacing = 4,
                FlexibleWidth = true,
                Alignment = "leading",
                FrameAlignment = "leading",
                Children = [.. details],
            });
        }
        var toggle = Text(expanded ? NativeSceneText.Less : NativeSceneText.More);
        rows.Add(new ActionButton($"{id}.toggle")
        {
            Style = "plain",
            AccessibilityText = toggle,
            Action = () => Fire(token => _presenter.ToggleDetailsAsync(result.Index, token)),
            Children =
            [
                new HStack($"{id}.toggle.row")
                {
                    Children =
                    [
                        style.Text($"{id}.toggle.text", toggle, SourceTextRole.Caption1, NextTextTone.Secondary),
                        NextStyle.Glyph($"{id}.toggle.symbol", expanded ? "chevron.up" : "chevron.down",
                            AppColors.PrimaryText, imageScale: NextStyle.SourceImageScale),
                    ],
                },
            ],
        });
        return style.Card(id, [.. rows], spacing: 6);
    }

    // Source InputBar (DockedBar): the description field, New scene and Grade, padded 8 and the
    // gutter on the page colour. Typing re-renders only when Grade turns on or off.
    private void Grade()
    {
        _inputFocused = false;
        Fire(_presenter.GradeAsync);
    }

    private Surface InputBar(NativeSceneState state, NextStyle style, double gutter)
    {
        _canGrade = _presenter.State.CanGrade;
        // Source: while grading, Grade is the disabled custom button with only a spinner in it.
        Element grade = state.IsGrading
            ? new Surface(NativeSceneAccess.Grade)
            {
                MinHeight = SourceUiLayout.MinimumTouchHeight,
                Alignment = "center",
                FrameAlignment = "center",
                PaddingLeading = 14,
                PaddingTrailing = 14,
                CornerRadius = style.Appearance.BootstrapRadius,
                BorderLight = style.Appearance.Text.Light,
                BorderDark = style.Appearance.Text.Dark,
                BorderWidth = style.Appearance.BootstrapBaseButtonBorderWidth,
                Opacity = 0.65,
                AccessibilityText = Text(NativeSceneText.Grade),
                Children = [new Progress("native.scene.grade.progress")],
            }
            : style.Button(NativeSceneAccess.Grade, string.Empty, Grade, enabled: _canGrade,
                symbol: "paperplane.fill", accessibilityText: Text(NativeSceneText.Grade),
                customAvailability: true, horizontalPadding: 14, imageScale: NextStyle.SourceImageScale);
        return new Surface("native.scene.input.bar")
        {
            Axis = "horizontal",
            Spacing = 8,
            FlexibleWidth = true,
            PaddingTop = 8,
            PaddingBottom = 8,
            PaddingLeading = gutter,
            PaddingTrailing = gutter,
            FillLight = AppColors.Page.Light,
            FillDark = AppColors.Page.Dark,
            Children =
            [
                style.InputBox("native.scene.input.box", new TextField(NativeSceneAccess.Input)
                {
                    LineHeight = NextStyle.InputLineHeight,
                    Placeholder = Text(NativeSceneText.DescribeWhatYouSee),
                    AccessibilityText = Text(NativeSceneText.DescribeWhatYouSee),
                    Value = _presenter.State.Draft,
                    PlaceholderColorLight = AppColors.Tertiary.Light,
                    PlaceholderColorDark = AppColors.Tertiary.Dark,
                    SpeechLanguage = KoreanSpeech,
                    Focused = _inputFocused,
                    FocusChanged = ChangeFocus,
                    // Source OnSubmit(GradeAsync): Return grades the answer.
                    SubmitBehavior = "dismiss",
                    Submitted = _ => Grade(),
                    Changed = value =>
                    {
                        _presenter.SetDraft(value);
                        if (_presenter.State.CanGrade != _canGrade)
                            _host.Publish();
                    },
                }),
                style.Button(NativeSceneAccess.NewScene, string.Empty,
                    () => Fire(_presenter.NewSceneAsync), NextButtonRole.Secondary, state.CanChangeScene,
                    symbol: "arrow.clockwise", accessibilityText: Text(NativeSceneText.Loading), customAvailability: true,
                    horizontalPadding: 12, imageScale: NextStyle.SourceImageScale),
                grade,
            ],
        };
    }

    // Source RenderSheet (scene-gallery-overlay): header, URL bar, Choose Photo, notices and the
    // image grid, padded 16 on the page colour.
    private Scroll Gallery(NativeSceneState state, NativeSceneGallery gallery, NextStyle style)
    {
        var header = new List<Element>
        {
            new Surface("native.scene.gallery.title.frame")
            {
                FlexibleWidth = true,
                FrameAlignment = "leading",
                Children = [style.Text("native.scene.gallery.title", Text(NativeSceneText.ImageGallery),
                    SourceTextRole.Title2, heading: true)],
            },
        };
        if (gallery.IsSelecting)
        {
            var label = string.Format(CultureInfo.CurrentCulture, Text(NativeSceneText.Delete), gallery.SelectedCount);
            header.Add(style.Button(NativeSceneAccess.GalleryDelete, label, () => Fire(_presenter.DeleteSelectedAsync),
                NextButtonRole.Danger, gallery.CanDelete, compact: true, symbol: "trash", accessibilityText: label));
        }
        header.Add(IconButton(NativeSceneAccess.GallerySelect,
            gallery.IsSelecting ? "checkmark.square.fill" : "checkmark.square",
            Text(NativeSceneText.SelectMultiple), () => Fire(_presenter.ToggleSelectModeAsync)));
        header.Add(IconButton(NativeSceneAccess.GalleryClose, "xmark", Text(NativeSceneText.Cancel),
            () => Fire(_presenter.CloseGalleryAsync)));
        _canAdd = _presenter.State.Gallery?.CanAddUrl == true;
        var rows = new List<Element>
        {
            new Surface("native.scene.gallery.header")
            {
                Axis = "horizontal",
                Spacing = 4,
                FlexibleWidth = true,
                Children = [.. header],
            },
            new Surface("native.scene.gallery.add.row")
            {
                Axis = "horizontal",
                Spacing = 8,
                FlexibleWidth = true,
                Children =
                [
                    style.InputBox("native.scene.gallery.url.box", new TextField(NativeSceneAccess.GalleryUrl)
                    {
                        LineHeight = NextStyle.InputLineHeight,
                        Placeholder = Text(NativeSceneText.PasteImageUrl),
                        AccessibilityText = Text(NativeSceneText.PasteImageUrl),
                        Value = _presenter.State.Gallery?.NewImageUrl ?? string.Empty,
                        PlaceholderColorLight = AppColors.Tertiary.Light,
                        PlaceholderColorDark = AppColors.Tertiary.Dark,
                        // Source OnSubmit(AddImageUrlAsync).
                        SubmitBehavior = "dismiss",
                        Focused = _urlFocused,
                        FocusChanged = ChangeUrlFocus,
                        Submitted = _ => Fire(_presenter.AddImageUrlAsync),
                        Changed = value =>
                        {
                            _presenter.SetNewImageUrl(value);
                            if ((_presenter.State.Gallery?.CanAddUrl == true) != _canAdd)
                                _host.Publish();
                        },
                    }),
                    style.Button(NativeSceneAccess.GalleryAdd, Text(NativeSceneText.AddImage),
                        AddImageUrl, enabled: _canAdd, symbol: "plus",
                        accessibilityText: Text(NativeSceneText.AddImage), customAvailability: true,
                        horizontalPadding: 12),
                ],
            },
            // Captain-approved system photo picker; it presents itself over the sheet.
            // Source LabelButton(FilledSecondary, 12) with SetCustomButtonAvailability: the app's
            // Bootstrap box as the picker's environment button style.
            new PhotosPicker(NativeSceneAccess.GalleryPickPhoto)
            {
                Title = Text(NativeSceneText.ChoosePhoto),
                Symbol = "photo.badge.plus",
                Style = "automatic",
                BorderRadius = -1,
                IsEnabled = !gallery.IsSaving,
                AccessibilityText = Text(NativeSceneText.ChoosePhoto),
                Picked = OnPhotoPicked,
                Cancelled = _ => { },
                Failed = code => Fire(token => _presenter.PhotoPickFailedAsync(code, token)),
            }.ButtonStyle(style.Button(NativeSceneAccess.GalleryPickPhoto + ".style", Text(NativeSceneText.ChoosePhoto),
                static () => { }, NextButtonRole.Secondary, !gallery.IsSaving, customAvailability: true,
                horizontalPadding: 12).BootstrapStyle()),
        };
        if (Notices(state, style, "native.scene.gallery") is { } notices)
            rows.Add(notices);
        if (gallery.IsLoading)
            rows.Add(new Progress(NativeSceneAccess.GalleryLoading) { Title = string.Empty, AccessibilityText = Text(NativeSceneText.Loading) });
        else if (gallery.Items.IsDefaultOrEmpty)
            rows.Add(new Surface("native.scene.gallery.empty.frame")
            {
                FlexibleWidth = true,
                FrameAlignment = "center",
                Children = [style.Text(NativeSceneAccess.GalleryEmpty, Text(NativeSceneText.GalleryEmpty),
                    SourceTextRole.Body2, NextTextTone.Secondary)],
            });
        else
            rows.Add(new VGrid("native.scene.gallery.grid")
            {
                Columns = style.ViewportWidth < 600 ? 3 : 5,
                Spacing = 8,
                RowSpacing = 8,
                Children = [.. gallery.Items.Select(item => GalleryTile(state, item, gallery.IsSelecting, style))],
            });
        return new Scroll(NativeSceneAccess.Gallery)
        {
            Padding = 0,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children =
            [
                new Surface("native.scene.gallery.rows")
                {
                    Spacing = 12,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    FrameAlignment = "leading",
                    PaddingTop = 16,
                    PaddingLeading = 16,
                    PaddingTrailing = 16,
                    PaddingBottom = 16,
                    Children = [.. rows],
                },
            ],
        };
    }

    private static ActionButton IconButton(string id, string symbol, string label, Action action) => new(id)
    {
        Style = "plain",
        AccessibilityText = label,
        Action = action,
        PaddingTop = 8,
        PaddingBottom = 8,
        PaddingLeading = 8,
        PaddingTrailing = 8,
        Children = [new AppSymbol(id + ".symbol") { Name = symbol, ImageScale = NextStyle.SourceImageScale }],
    };

    // Source GalleryTile: the image 96 high, the "Current" badge and the select circle, on a
    // card (bordered when checked or current); a tap selects or switches the scene.
    private ActionButton GalleryTile(NativeSceneState state, NativeSceneGalleryItem item, bool selecting, NextStyle style)
    {
        var appearance = style.Appearance;
        var id = item.AccessibilityId;
        Element picture = item.Load switch
        {
            NativeSceneImageLoad.Loaded when item.Bytes is { } bytes => new ByteImage(id + ".image")
            {
                Data = bytes,
                ContentMode = "fit",
                Height = 96,
                Label = Text(NativeSceneText.SceneImage),
            },
            NativeSceneImageLoad.Failed => new Surface(id + ".failed")
            {
                MinHeight = 96,
                FrameAlignment = "center",
                Children = [NextStyle.Glyph(id + ".failed.symbol", "photo", AppColors.Text, imageScale: NextStyle.SourceImageScale)],
            },
            _ => new Surface(id + ".loading")
            {
                MinHeight = 96,
                FrameAlignment = "center",
                Children = [new Progress(id + ".spinner") { Title = string.Empty, AccessibilityText = Text(NativeSceneText.Loading) }],
            },
        };
        var parts = new List<Element>
        {
            new Surface(id + ".picture") { FlexibleWidth = true, FrameAlignment = "center", Children = [picture] },
        };
        var marks = new List<Element>();
        if (item.IsCurrent)
            marks.Add(new Surface($"{id}.current")
            {
                PaddingTop = 2,
                PaddingBottom = 2,
                PaddingLeading = 6,
                PaddingTrailing = 6,
                CornerRadius = appearance.BootstrapRadius,
                FillLight = AppColors.Primary.Light,
                FillDark = AppColors.Primary.Dark,
                Children = [style.Text($"{id}.current.text", Text(NativeSceneText.Current), SourceTextRole.BadgeSmall,
                    color: new SourceColorPair("#FFFFFF", "#FFFFFF"))],
            });
        if (selecting)
            marks.Add(NextStyle.Glyph($"{id}.checked", item.IsChecked ? "checkmark.circle.fill" : "circle", imageScale: NextStyle.SourceImageScale));
        if (marks.Count > 0)
            parts.Add(new Surface(id + ".marks") { Axis = "horizontal", Spacing = 4, Children = [.. marks] });
        var bordered = item.IsChecked || item.IsCurrent;
        var label = item.IsCurrent
            ? $"{Text(NativeSceneText.SceneImage)} {item.Number}, {Text(NativeSceneText.Current)}"
            : $"{Text(NativeSceneText.SceneImage)} {item.Number}";
        return new ActionButton(id)
        {
            Style = "plain",
            IsEnabled = selecting || !state.IsGrading,
            DisabledOpacity = 0.5,
            AccessibilityText = label,
            Action = () => Fire(token => _presenter.TapGalleryItemAsync(item.Id, token)),
            Children =
            [
                new Surface(id + ".tile")
                {
                    Spacing = 4,
                    FlexibleWidth = true,
                    Alignment = "leading",
                    PaddingTop = 4,
                    PaddingLeading = 4,
                    PaddingBottom = 4,
                    PaddingTrailing = 4,
                    CornerRadius = 16,
                    // Source BorderedCard is the list-row surface with a 1-point border.
                    FillLight = bordered ? appearance.ListRowSurface.Light : AppColors.Card.Light,
                    FillDark = bordered ? appearance.ListRowSurface.Dark : AppColors.Card.Dark,
                    BorderLight = bordered ? AppColors.Border.Light : string.Empty,
                    BorderDark = bordered ? AppColors.Border.Dark : string.Empty,
                    BorderWidth = bordered ? 1 : 0,
                    Children = [.. parts],
                },
            ],
        };
    }

    // Source OnPhotoPicked: the picker's bytes (HEIC up to 25 MB) become a JPEG under the
    // image limit; a photo that cannot be read is the picker's "loadFailed".
    private void OnPhotoPicked(PhotoPick photo)
    {
        var normalized = NativeScenePhotoNormalizer.Normalize(photo.Bytes);
        if (normalized is null)
        {
            Fire(token => _presenter.PhotoPickFailedAsync("loadFailed", token));
            return;
        }
        Fire(token => _presenter.AddPhotoAsync(normalized, token));
    }

    public void Dispose()
    {
        _presenter.StateChanged -= OnStateChanged;
        _presenter.Dispose();
    }
}
