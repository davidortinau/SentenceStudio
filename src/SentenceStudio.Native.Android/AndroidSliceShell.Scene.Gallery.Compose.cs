using System.Globalization;
using AndroidX.Compose;
using AndroidX.Compose.Runtime;
using AndroidX.Compose.UI.Graphics;
using AndroidX.Compose.UI.Graphics.Painter;
using SentenceStudio.Native;
using Bitmap = Android.Graphics.Bitmap;
using ComposeButton = AndroidX.Compose.Button;
using ImageDecoder = Android.Graphics.ImageDecoder;

namespace SentenceStudio.Native.Android;

/// <summary>
/// The learner's pictures in Describe a Scene (iOS SceneComponent.Gallery): how one is drawn, and the sheet
/// with all of them: one to describe, more to add from the photos or by a link, and some to delete.
/// </summary>
internal sealed partial class AndroidSliceShell
{
    private const int SceneMaxPickedBytes = 25 * 1024 * 1024;
    private const int SceneMaxPhotoEdge = 2048;
    private const int SceneTileEdge = 480;
    private const int SceneTileHeight = 118;

    private int SceneColumns => WindowWidthDp < 600 ? 2 : 3;

    private readonly Dictionary<string, (byte[] Source, Bitmap? Bitmap)> _sceneBitmaps = new(StringComparer.Ordinal);

    /// <summary>The field for a link is open.</summary>
    private bool _scenePasting;

    private readonly LineDraft _sceneLink = new();

    // ---- A picture ----------------------------------------------------------------------------

    /// <summary>The picture, whole, no larger than the room it is given. Its name does not say what is in it: that is the answer.</summary>
    private ComposableNode ScenePicture(NativeSceneImage image, double width, double height, AndroidVisualPalette palette)
    {
        if (image.Load == NativeSceneImageLoad.Loading)
            return new Box
            {
                Modifier.FillMaxWidth().TestTag(NativeSceneAccess.ImageLoading)
                    .Semantics(semantics => semantics.ContentDescription(Localize(NativeSceneText.Loading))),
                WaitBlock(NativeSceneAccess.ImageLoading + ".picture", (int)Math.Max(80, height), palette, AndroidVisualTheme.ControlRadius),
                new CircularProgressIndicator { Modifier = Modifier.Align(Alignment.Center).Size(28) },
            };
        if (image is not { Load: NativeSceneImageLoad.Loaded, Bytes: { } bytes } || SceneBitmap(image.Id, bytes, SceneMaxPhotoEdge) is not { } bitmap)
            return MessageBlock(Localize(NativeSceneText.ImageFailed), NativeMessageKind.Warning, palette, NativeSceneAccess.ImageFailed, compact: true);
        var scale = Math.Min(Math.Max(60, width) / bitmap.Width, Math.Max(60, height) / bitmap.Height);
        return new Column(Arrangement.Center, Alignment.Horizontal.CenterHorizontally)
        {
            Modifier.FillMaxWidth(),
            SceneDrawn(bitmap, SceneWords["Scene_PictureToDescribe"], Modifier.Size((float)(bitmap.Width * scale), (float)(bitmap.Height * scale))
                .Clip(Shape.RoundedCorners(AndroidVisualTheme.ControlRadius)).TestTag(NativeSceneAccess.Image)),
        };
    }

    private static Image SceneDrawn(Bitmap bitmap, string? label, Modifier place) => new(BitmapPainterKt.BitmapPainter(
        image: AndroidImageBitmap_androidKt.AsImageBitmap(bitmap), srcOffset: 0L, srcSize: ((long)bitmap.Width << 32) | (uint)bitmap.Height, filterQuality: 1), label)
    {
        Modifier = place,
        ContentScale = ContentScale.Fit,
    };

    /// <summary>A bitmap for each picture and size, decoded once for the same bytes.</summary>
    private Bitmap? SceneBitmap(string id, byte[] bytes, int edge)
    {
        var key = $"{id}.{edge}";
        if (_sceneBitmaps.TryGetValue(key, out var cached) && ReferenceEquals(cached.Source, bytes))
            return cached.Bitmap;
        cached.Bitmap?.Dispose();
        var bitmap = DecodeSampled(bytes, edge);
        _sceneBitmaps[key] = (bytes, bitmap);
        return bitmap;
    }

    private void ClearSceneBitmaps()
    {
        foreach (var entry in _sceneBitmaps.Values)
            entry.Bitmap?.Dispose();
        _sceneBitmaps.Clear();
    }

    /// <summary>A photo keeps how the phone was held beside its pixels, so it is decoded the way that turns it upright.</summary>
    private static Bitmap? DecodeSampled(byte[] encoded, int maxEdge)
    {
        try
        {
            using var source = ImageDecoder.CreateSource(encoded);
            using var smaller = new SampledPicture(maxEdge);
            return ImageDecoder.DecodeBitmap(source, smaller);
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or IOException)
        {
            global::Android.Util.Log.Warn("SentenceStudio.Native", $"Scene picture could not be decoded ({ex.GetType().Name}).");
            return null;
        }
    }

    private sealed class SampledPicture(int maxEdge) : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
        {
            var sample = 1;
            while (Math.Max(info.Size.Width, info.Size.Height) / sample > maxEdge)
                sample *= 2;
            decoder.SetTargetSampleSize(sample);
            // It is also written out again as a JPEG.
            decoder.Allocator = global::Android.Graphics.ImageDecoderAllocator.Software;
        }
    }

    // ---- Adding one ---------------------------------------------------------------------------

    /// <summary>Launches the system photo picker; the chosen image is read, downscaled and saved off the UI thread.</summary>
    private void PickScenePhoto()
    {
        if (_scene is not { } presenter || Scene.Gallery is not { IsSaving: false })
            return;
        if (!activity.LaunchPhotoPicker(uri =>
            {
                if (uri is null || !ReferenceEquals(_scene, presenter))
                    return;
                var resolver = activity.ContentResolver;
                _ = Task.Run(async () =>
                {
                    var photo = resolver is null ? null : ReadScenePhoto(resolver, uri);
                    await RunActivityAsync(token => photo is null ? presenter.PhotoPickFailedAsync("loadFailed", token) : presenter.AddPhotoAsync(photo, token),
                        () => ShowScene(presenter));
                });
            }))
            SceneCommand((scene, token) => scene.PhotoPickFailedAsync("loadFailed", token));
    }

    /// <summary>Reads at most 25 MB (the iOS picker limit) and re-encodes as JPEG with a 2048-pixel long edge.</summary>
    private static NativeScenePickedPhoto? ReadScenePhoto(
        global::Android.Content.ContentResolver resolver, global::Android.Net.Uri uri)
    {
        try
        {
            using var input = resolver.OpenInputStream(uri);
            if (input is null)
                return null;
            using var buffer = new MemoryStream();
            var chunk = new byte[64 * 1024];
            int read;
            while ((read = input.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buffer.Length + read > SceneMaxPickedBytes)
                    return null;
                buffer.Write(chunk, 0, read);
            }
            var encoded = buffer.ToArray();
            using var bitmap = DecodeSampled(encoded, SceneMaxPhotoEdge);
            if (bitmap is null)
                return null;
            using var output = new MemoryStream();
            if (!bitmap.Compress(Bitmap.CompressFormat.Jpeg!, 85, output))
                return null;
            var bytes = output.ToArray();
            return bytes.Length is > 0 and <= NativeSceneImageStore.MaxImageBytes
                ? new NativeScenePickedPhoto(bytes, "image/jpeg")
                : null;
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or IOException)
        {
            global::Android.Util.Log.Warn("SentenceStudio.Native",
                $"Scene photo could not be read ({ex.GetType().Name}).");
            return null;
        }
    }

    // ---- The sheet ----------------------------------------------------------------------------

    private void AddSceneLink() => SceneCommand((scene, token) => scene.AddImageUrlAsync(token));

    private ComposableNode SceneGallerySheet(NativeSceneGallery gallery, NativeSceneState state, AndroidVisualPalette palette) => new Composed(composer =>
    {
        const string id = NativeSceneAccess.Gallery;
        var open = composer.Remember(() => new SheetStateHolder(skipPartiallyExpanded: true));
        var content = new Column(Arrangement.SpacedBy(12))
        {
            Modifier.FillMaxWidth().FillMaxHeight(0.94f).Padding(horizontal: AndroidVisualTheme.PagePadding, vertical: 0).ImePadding(),
            SceneGalleryHeader(gallery, palette),
        };
        // The sheet covers the shell's toast, so what went well is said in it too.
        foreach (var notice in ActivityNotices(NativeSceneAccess.Notice, state.Notices, palette, all: true))
            content.Add(notice);
        if (_scenePasting && !gallery.IsSelecting)
            content.Add(SceneLinkRow(gallery));
        content.Add(gallery.IsLoading ? new Column(Arrangement.SpacedBy(12))
            {
                Modifier.FillMaxWidth().Weight(1f),
                WaitSaid(NativeSceneAccess.GalleryLoading, Localize("Common_Loading"), palette),
                WaitRow(NativeSceneAccess.GalleryLoading + ".row.0", SceneColumns, SceneTileHeight, palette, 8),
                WaitRow(NativeSceneAccess.GalleryLoading + ".row.1", SceneColumns, SceneTileHeight, palette, 8),
            }
            : gallery.Items.IsDefaultOrEmpty ? new Box
            {
                Modifier.FillMaxWidth().Weight(1f),
                ActivitySized(NativeSceneAccess.GalleryEmpty, Localize(NativeSceneText.GalleryEmpty), ActivityLabelSize, palette.SecondaryText),
            }
            : new LazyVerticalGrid<NativeSceneGalleryItem>(GridCells.Fixed(SceneColumns), gallery.Items, item => SceneTile(item, gallery.IsSelecting, state.IsGrading, palette))
            {
                Key = item => item.Id,
                Modifier = Modifier.FillMaxWidth().Weight(1f).TestTag(id + ".grid"),
                VerticalArrangement = Arrangement.SpacedBy(12),
                HorizontalArrangement = Arrangement.SpacedBy(12),
            });
        content.Add(SceneGalleryButtons(gallery, palette));
        var sheet = new ModalBottomSheet(() => SceneCommand((scene, token) => scene.CloseGalleryAsync(token)), open)
        {
            Modifier = PopupWindowSemantics(Modifier.TestTag(id)),
        };
        sheet.Add(content);
        return sheet;
    });

    private ComposableNode SceneGalleryHeader(NativeSceneGallery gallery, AndroidVisualPalette palette)
    {
        const string id = NativeSceneAccess.Gallery;
        var tools = new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically);
        if (gallery.IsSelecting || !gallery.Items.IsDefaultOrEmpty)
            tools.Add(Action(gallery.IsSelecting ? Localize(NativeSceneText.Cancel) : SceneWords["Scene_DeleteSome"], NativeSceneAccess.GallerySelect,
                () => SceneCommand((scene, token) => scene.ToggleSelectModeAsync(token)), !gallery.IsSaving, primary: false, fillWidth: false));
        var close = new IconButton(() => SceneCommand((scene, token) => scene.CloseGalleryAsync(token)))
        {
            Modifier = Modifier.TestTag(NativeSceneAccess.GalleryClose).Semantics(semantics => semantics.ContentDescription(Localize("Common_Close"))),
        };
        close.Add(new Icon(Icons.Default.Close, null) { Modifier = Modifier.Size(24), Tint = palette.Text });
        tools.Add(close);
        return ActivityBeside(Modifier.FillMaxWidth().TestTag(id + ".header"), 12,
            new Box { ActivityStacks ? Modifier.FillMaxWidth() : Modifier.Weight(1f), ActivityTitle(id + ".title", SceneWords["Scene_YourPictures"], 26, palette.Text) }, tools);
    }

    private ComposableNode SceneLinkRow(NativeSceneGallery gallery) => new Composed(composer =>
    {
        var label = SceneWords["Scene_PictureLink"];
        var focus = composer.Remember(() => new FocusRequester());
        composer.Effect(AndroidEffectKey.Of(NativeSceneAccess.GalleryUrl + ".focus"), _ =>
        {
            RequestFocusQuietly(focus);
            return Task.CompletedTask;
        });
        var options = KeyboardOptionsCompanion.Default;
        var field = new OutlinedTextField(_sceneLink.Field, enabled: !gallery.IsSaving, singleLine: true)
        {
            Modifier = Modifier.Weight(1f).FocusRequester(focus).TestTag(NativeSceneAccess.GalleryUrl).Semantics(semantics => semantics.ContentDescription(label)),
            Label = new Text(label),
            KeyboardOptions = options.Copy(options.Capitalization, Java.Lang.Boolean.False, AndroidX.Compose.KeyboardType.Uri, AndroidX.Compose.ImeAction.Done,
                options.PlatformImeOptions, options.ShowKeyboardOnFocus, options.HintLocales),
            KeyboardActions = KeyboardActionsHelper.Create(onDone: AddSceneLink),
        };
        return new Row(Arrangement.SpacedBy(8), Alignment.Vertical.CenterVertically)
        {
            Modifier.FillMaxWidth(),
            field,
            Action(SceneWords["WordAssoc_Add"], NativeSceneAccess.GalleryAdd, AddSceneLink, !gallery.IsSaving && !string.IsNullOrWhiteSpace(_sceneLink.Text), fillWidth: false),
        };
    });

    private ComposableNode SceneGalleryButtons(NativeSceneGallery gallery, AndroidVisualPalette palette)
    {
        var bar = new Column(Arrangement.SpacedBy(8)) { Modifier.FillMaxWidth().Padding(bottom: 12).TestTag(NativeSceneAccess.Gallery + ".buttons") };
        if (gallery.IsSelecting)
        {
            bar.Add(DangerAction(string.Format(CultureInfo.CurrentCulture, Localize(NativeSceneText.Delete), gallery.SelectedCount), NativeSceneAccess.GalleryDelete,
                () => SceneCommand((scene, token) => scene.DeleteSelectedAsync(token)), gallery.CanDelete, palette));
            return bar;
        }
        var add = Action(SceneWords["Scene_AddPhoto"], NativeSceneAccess.GalleryPickPhoto, PickScenePhoto, !gallery.IsSaving);
        foreach (var button in _scenePasting ? [add] : ActivityPair(SceneScreen, Action(SceneWords["Scene_PasteLink"], NativeSceneAccess.GalleryUrl + ".open",
                     () => Publish(() => _scenePasting = true), !gallery.IsSaving, primary: false), add, ".gallery"))
            bar.Add(button);
        return bar;
    }

    /// <summary>A picture to choose, or to mark for deleting. What it is now is said in words and by a mark, not by its border alone.</summary>
    private ComposableNode SceneTile(NativeSceneGalleryItem item, bool selecting, bool grading, AndroidVisualPalette palette)
    {
        var id = item.AccessibilityId;
        var name = SceneWords.Sentence.Format("Scene_PictureNumber", item.Number);
        var now = SceneWords["Scene_Now"];
        var marked = item.IsChecked || item.IsCurrent && !selecting;
        var place = Modifier.FillMaxWidth().Height(SceneTileHeight)
            .Background(palette.Elevated, Shape.RoundedCorners(8)).Border(marked ? 3 : 1, marked ? palette.PrimaryText : palette.Border, 8)
            .TestTag(id)
            .Semantics(semantics =>
            {
                semantics.ContentDescription(item.IsCurrent ? $"{name}, {now}" : name);
                semantics.Role(SemanticsRole.Button);
                if (selecting)
                    semantics.Selected(item.IsChecked);
            });
        if (selecting || !grading)
            place = place.Clickable(() => SceneCommand((scene, token) => scene.TapGalleryItemAsync(item.Id, token)));
        var tile = new Box
        {
            place,
            item is { Load: NativeSceneImageLoad.Loaded, Bytes: { } bytes } && SceneBitmap(item.Id, bytes, SceneTileEdge) is { } bitmap
                ? SceneDrawn(bitmap, null, Modifier.FillMaxSize().Padding(4))
                : item.Load == NativeSceneImageLoad.Loading ? new CircularProgressIndicator { Modifier = Modifier.Align(Alignment.Center).Size(24) }
                : new Box { Modifier.Align(Alignment.Center).Padding(8), ActivitySmall(id + ".failed", Localize(NativeSceneText.ImageFailed), palette) },
        };
        if (item.IsCurrent)
            tile.Add(new Box
            {
                Modifier.Align(Alignment.BottomStart).Padding(8).Background(palette.Primary, Shape.RoundedCorners(6)).Padding(horizontal: 8, vertical: 2),
                ActivitySized(id + ".current", now, ActivityLabelSize, palette.OnPrimary, FontWeight.SemiBold),
            });
        if (selecting)
            tile.Add(new Box
            {
                Modifier.Align(Alignment.TopEnd).Padding(8).Size(28).Background(palette.Background, Shape.RoundedCorners(14)).Border(2, item.IsChecked ? palette.PrimaryText : palette.SecondaryText, 14)
                    .TestTag(id + ".checked"),
                item.IsChecked ? new Icon(Icons.Default.Check, null) { Modifier = Modifier.Align(Alignment.Center).Size(20), Tint = palette.PrimaryText } : new Box(),
            });
        return tile;
    }
}
