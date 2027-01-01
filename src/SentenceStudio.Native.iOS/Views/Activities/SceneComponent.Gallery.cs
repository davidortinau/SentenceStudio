using System.Globalization;
using Microsoft.SwiftUI.Elements;
using SentenceStudio.Native.iOS.Platform;
using SentenceStudio.Native.iOS.Styling;

namespace SentenceStudio.Native.iOS.Views.Activities;

/// <summary>The learner's pictures: one to describe, more to add from the photos or by a link, and some to delete.</summary>
internal sealed partial class SceneComponent
{
    private const double TileHeight = 118;
    private bool _pasting;
    private bool _linkFocused;

    private void AddLink()
    {
        _linkFocused = false;
        Fire(_presenter.AddImageUrlAsync);
    }

    private Element Gallery(NativeSceneState state, NativeSceneGallery gallery, AppStyle style)
    {
        const string id = NativeSceneAccess.Gallery;
        var title = style.Sized(id + ".title", _text["Scene_YourPictures"], 26 * style.TextScale, 700).Frame(maxWidth: double.PositiveInfinity, alignment: Alignment.Leading);
        List<Element> tools = gallery.Items.IsDefaultOrEmpty && !gallery.IsSelecting ? []
            : [style.Button(NativeSceneAccess.GallerySelect, gallery.IsSelecting ? Text(NativeSceneText.Cancel) : _text["Scene_DeleteSome"], () => Fire(_presenter.ToggleSelectModeAsync), AppButtonRole.Secondary, !gallery.IsSaving)];
        tools.Add(AnswerParts.Circle(NativeSceneAccess.GalleryClose, "xmark", Text("Common_Close"), () => Fire(_presenter.CloseGalleryAsync)));
        List<Element> rows =
        [
            AnswerParts.Beside(id + ".header", 12, style, title, new HStack(id + ".tools") { Spacing = 8, Children = [.. tools] }),
            .. ActivityScreen.Notices(NativeSceneAccess.Notice, state.Notices, style),
        ];
        if (_pasting && !gallery.IsSelecting)
            rows.Add(AnswerParts.Beside(id + ".link", 8, style, style.InputBox(id + ".url.box", LinkField(gallery)),
                style.Button(NativeSceneAccess.GalleryAdd, _text["WordAssoc_Add"], AddLink, enabled: gallery.CanAddUrl, customAvailability: true)));
        if (gallery.IsLoading)
        {
            var (columns, wide) = (style.ViewportWidth < 600 ? 2 : 3, Math.Max(1, style.ViewportWidth - 32));
            rows.Add(_wait.Said(NativeSceneAccess.GalleryLoading, Text("Common_Loading"), style));
            rows.AddRange(Enumerable.Range(0, 2).Select(row => _wait.Row($"{NativeSceneAccess.GalleryLoading}.row.{row}", columns, wide / columns * 0.75, wide)));
        }
        else if (gallery.Items.IsDefaultOrEmpty)
            rows.Add(style.Text(NativeSceneAccess.GalleryEmpty, Text(NativeSceneText.GalleryEmpty), TextRole.Body1, AppTextTone.Secondary));
        else
            rows.Add(new VGrid(id + ".grid")
            {
                Columns = style.ViewportWidth < 600 ? 2 : 3,
                Spacing = 12,
                RowSpacing = 12,
                Children = [.. gallery.Items.Select(item => Tile(state, item, gallery.IsSelecting, style))],
            });
        return new Scroll(id)
        {
            Padding = 16,
            BackgroundLight = AppColors.Page.Light,
            BackgroundDark = AppColors.Page.Dark,
            Children = [new VStack(id + ".rows") { Spacing = 16, Alignment = HorizontalAlignment.Leading, Children = [.. rows] }.Frame(maxWidth: double.PositiveInfinity)],
        }.SafeAreaInset(VerticalEdge.Bottom, 0, [new VStack(id + ".buttons") { Children = [GalleryButtons(gallery, style)] }
            .Padding(new EdgeInsets(8, 16, 8, 16)).Frame(maxWidth: double.PositiveInfinity).Background(AppColors.Page.ToColor())]);
    }

    private Element GalleryButtons(NativeSceneGallery gallery, AppStyle style)
    {
        if (gallery.IsSelecting)
        {
            var label = string.Format(CultureInfo.CurrentCulture, Text(NativeSceneText.Delete), gallery.SelectedCount);
            return style.Button(NativeSceneAccess.GalleryDelete, label, () => Fire(_presenter.DeleteSelectedAsync), AppButtonRole.Danger, gallery.CanDelete, symbol: "trash", accessibilityText: label, fullWidth: true);
        }
        var add = _text["Scene_AddPhoto"];
        // The approved system photo picker, with the look of the app's own main button.
        Element photo = new PhotosPicker(NativeSceneAccess.GalleryPickPhoto)
        {
            Title = add,
            Style = "automatic",
            BorderRadius = -1,
            IsEnabled = !gallery.IsSaving,
            AccessibilityText = add,
            Picked = OnPhotoPicked,
            Cancelled = _ => { },
            Failed = code => Fire(token => _presenter.PhotoPickFailedAsync(code, token)),
        }.ButtonStyle(style.Button(NativeSceneAccess.GalleryPickPhoto + ".style", add, static () => { }, enabled: !gallery.IsSaving, customAvailability: true, fullWidth: true).BootstrapStyle());
        return _pasting ? photo : _screen.Pair(style, style.Button(NativeSceneAccess.GalleryUrl + ".open", _text["Scene_PasteLink"], () =>
        {
            _pasting = _linkFocused = true;
            _host.Publish();
        }, AppButtonRole.Secondary, !gallery.IsSaving, fullWidth: true), photo, ".gallery");
    }

    private TextField LinkField(NativeSceneGallery gallery) => new(NativeSceneAccess.GalleryUrl)
    {
        LineHeight = AppStyle.InputLineHeight,
        Placeholder = _text["Scene_PictureLink"],
        AccessibilityText = _text["Scene_PictureLink"],
        Value = gallery.NewImageUrl,
        PlaceholderColorLight = AppColors.Tertiary.Light,
        PlaceholderColorDark = AppColors.Tertiary.Dark,
        SubmitBehavior = "dismiss",
        Focused = _linkFocused,
        FocusChanged = focused =>
        {
            if (_linkFocused == focused)
                return;
            _linkFocused = focused;
            _host.Publish();
        },
        Submitted = _ => AddLink(),
        Changed = value =>
        {
            var could = _state.Gallery?.CanAddUrl;
            _presenter.SetNewImageUrl(value);
            _state = _presenter.State;
            if (_state.Gallery?.CanAddUrl != could)
                _host.Publish();
        },
    };

    private ActionButton Tile(NativeSceneState state, NativeSceneGalleryItem item, bool selecting, AppStyle style)
    {
        var id = item.AccessibilityId;
        var shape = Shape.RoundedRectangle(8);
        Element picture = item switch
        {
            { Load: NativeSceneImageLoad.Loaded, Bytes: { } bytes } => new ByteImage(id + ".image") { Data = bytes, ContentMode = "fit", Height = TileHeight },
            { Load: NativeSceneImageLoad.Failed } => AppStyle.Glyph(id + ".failed.symbol", "photo", AppColors.Secondary, size: 28),
            _ => new Progress(id + ".spinner") { Title = string.Empty, AccessibilityText = Text(NativeSceneText.Loading) },
        };
        picture = picture.Frame(maxWidth: double.PositiveInfinity, minHeight: TileHeight, maxHeight: TileHeight).Background(shape.Fill(AppColors.Elevated.ToColor())).ClipShape(shape);
        var marked = item.IsChecked || item.IsCurrent && !selecting;
        picture = picture.Overlay(shape.StrokeBorder((marked ? AppColors.PrimaryText : AppColors.Border).ToColor(), marked ? 3 : 1));
        // The row under it is there for every picture, so they stand in line.
        List<Element> marks = selecting ? [AppStyle.Glyph($"{id}.checked", item.IsChecked ? "checkmark.circle.fill" : "circle", AppColors.PrimaryText, size: 22)] : [];
        marks.Add(style.Sized($"{id}.current", item.IsCurrent ? _text["Scene_Now"] : " ", ActivityScreen.LabelSize * style.TextScale, 600));
        var name = _text.Sentence.Format("Scene_PictureNumber", item.Number);
        return new ActionButton(id)
        {
            Style = "plain",
            IsEnabled = selecting || !state.IsGrading,
            DisabledOpacity = 0.5,
            AccessibilityText = item.IsCurrent ? $"{name}, {_text["Scene_Now"]}" : name,
            AccessibilitySelected = item.IsChecked,
            Action = () => Fire(token => _presenter.TapGalleryItemAsync(item.Id, token)),
            Children = [new VStack(id + ".tile") { Spacing = 4, Alignment = HorizontalAlignment.Leading, Children = [picture, new HStack(id + ".marks") { Spacing = 6, Children = [.. marks] }] }.ContentShape(Shape.Rectangle)],
        };
    }

    // The picker's bytes (HEIC up to 25 MB) become a JPEG under the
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
}
