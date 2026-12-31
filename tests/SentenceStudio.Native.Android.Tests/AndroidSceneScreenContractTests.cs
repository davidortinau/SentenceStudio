using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Describe a Scene (AndroidSliceShell.Scene.Compose.cs and .Scene.Gallery.Compose.cs). The Compose shell cannot be loaded off a device,
/// so its source is pinned; the rules are the shared presenter's, with tests of their own.
/// </summary>
public sealed class AndroidSceneScreenContractTests
{
    // Its name must not describe it: that would give the answer away.
    [Fact]
    public void ThePictureIsNamedButNotDescribed()
    {
        var picture = SourceSlice.Between(Gallery, "private ComposableNode ScenePicture(", "private static Image SceneDrawn(");
        Assert.Contains("SceneWords[\"Scene_PictureToDescribe\"]", picture);
        Assert.DoesNotContain("Description", picture.Replace("ContentDescription", string.Empty));
    }

    // Tall, wide or square, all of it is shown.
    [Fact]
    public void ThePictureIsNeverCropped()
    {
        Assert.Contains("Math.Min(Math.Max(60, width) / bitmap.Width, Math.Max(60, height) / bitmap.Height)", Gallery);
        Assert.Contains("ContentScale = ContentScale.Fit", Gallery);
        Assert.DoesNotContain("ContentScale.Crop", Gallery);
    }

    [Fact]
    public void ThePictureStaysBesideTheWritingTheFeedbackAndTheFinish()
    {
        Assert.Contains("(width, height) => ScenePicture(image, width, height, palette)", Scene);
        Assert.Contains("(width, height) => ScenePicture(seen, width, height, palette)", Scene);
        Assert.Contains("room.Height * (tight ? 0.45 : 0.5)", Scene);
        Assert.Contains("NativeSceneAccess.LookCloser", Scene);
    }

    // A picture goes only by the presenter, which shows the finish first when something was written about it.
    [Fact]
    public void AnotherPictureIsThePresentersToChoose()
    {
        Assert.Contains("NativeSceneAccess.NewScene, () => SceneCommand((scene, token) => scene.NewSceneAsync(token)), state.CanChangeScene", Scene);
        Assert.Contains("NativeSceneAccess.NextPicture, () => SceneCommand((scene, token) => scene.NewSceneAsync(token)), state.CanChangeScene", Scene);
    }

    // A long list of pictures is drawn as it is scrolled, and from small copies.
    [Fact]
    public void TheGalleryIsVirtualized_AndSaysWhichPictureIsNow()
    {
        Assert.Contains("new LazyVerticalGrid<NativeSceneGalleryItem>(", Gallery);
        Assert.Contains("SceneBitmap(item.Id, bytes, SceneTileEdge)", Gallery);
        Assert.Contains("item.IsCurrent ? $\"{name}, {now}\" : name", Gallery);
        Assert.Contains("semantics.Selected(item.IsChecked)", Gallery);
    }

    // The presenter empties the link once its picture is added; what is typed meanwhile is kept.
    [Fact]
    public void AnAddedLinkLeavesTheField() => Assert.Contains("_sceneLink.Follow(state.Gallery?.NewImageUrl ?? string.Empty);", Scene);

    private static string Scene => Source("Scene.Compose");

    private static string Gallery => Source("Scene.Gallery.Compose");

    private static string Source(string part) => File.ReadAllText(Path.Combine(typeof(AndroidSceneScreenContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!, $"AndroidSliceShell.{part}.cs")).ReplaceLineEndings("\n");
}
