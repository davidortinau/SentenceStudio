using System.Collections.Immutable;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

public static class NativeSceneAccess
{
    public const string Screen = "native.scene.screen";
    public const string Loading = "native.scene.loading";
    public const string Empty = "native.scene.empty";
    public const string EmptyGallery = "native.scene.empty.gallery";
    public const string EmptyBack = "native.scene.empty.back";
    public const string Error = "native.scene.error";
    public const string OpenGallery = "native.scene.gallery.open";
    public const string Image = "native.scene.image";
    public const string ImageLoading = "native.scene.image.loading";
    public const string ImageFailed = "native.scene.image.failed";
    public const string Subject = "native.scene.subject";
    public const string Action = "native.scene.action";
    public const string Title = "native.scene.title";
    public const string Progress = "native.scene.progress";
    /// <summary>From the picture on to the line.</summary>
    public const string Write = "native.scene.write";
    /// <summary>From the line back to the whole picture; what is typed stays.</summary>
    public const string LookCloser = "native.scene.look-closer";
    public const string Input = "native.scene.input";
    public const string NewScene = "native.scene.new";
    public const string Grade = "native.scene.grade";
    /// <summary>The feedback on a sentence, with ".title", ".reason", ".scores" and its lines' ids as suffixes.</summary>
    public const string Feedback = "native.scene.feedback";
    public const string WriteAnother = "native.scene.another";
    public const string Finish = "native.scene.finish";
    /// <summary>The finish; its sentences are "native.scene.summary.{group}.{index}".</summary>
    public const string Summary = "native.scene.summary";
    public const string NextPicture = "native.scene.next-picture";
    public const string Done = "native.scene.done";
    public const string Notices = "native.scene.notices";
    /// <summary>Notices are "native.scene.notice.{index}".</summary>
    public const string Notice = "native.scene.notice";
    public const string DismissNotices = "native.scene.notices.dismiss";
    public const string Gallery = "native.scene.gallery";
    public const string GalleryClose = "native.scene.gallery.close";
    public const string GallerySelect = "native.scene.gallery.select";
    public const string GalleryDelete = "native.scene.gallery.delete";
    public const string GalleryUrl = "native.scene.gallery.url";
    public const string GalleryAdd = "native.scene.gallery.add";
    public const string GalleryPickPhoto = "native.scene.gallery.photo";
    public const string GalleryLoading = "native.scene.gallery.loading";
    public const string GalleryEmpty = "native.scene.gallery.empty";
    /// <summary>Gallery tiles are "native.scene.gallery.item.{imageId}" with ".current" and ".checked" suffixes.</summary>
    public const string GalleryItem = "native.scene.gallery.item";
    public const string Back = "native.scene.back";
}

public static class NativeSceneText
{
    public const string Title = "Activity_DescribeScene";
    public const string Loading = "Scene_LoadingScene";
    public const string NoSceneImages = "Scene_NoSceneImages";
    /// <summary>Format: {0} = selected count.</summary>
    public const string Delete = "Scene_Delete";
    public const string GoBack = "Common_GoBack";
    public const string Cancel = "Common_Cancel";
    public const string Unavailable = "NativeActivity_LaunchUnavailable";
    // Source hard-coded English (Scene.razor), localized for native.
    public const string GalleryEmpty = "NativeScene_GalleryEmpty";
    public const string ImageFailed = "NativeScene_ImageFailed";
    public const string Dismiss = "NativeScene_DismissNotices";
    public const string OnlyPicture = "Scene_OnlyPicture";
    public const string NoImagesFound = "NativeScene_NoImagesFound";
    public const string LoadFailed = "NativeScene_LoadFailed";
    public const string GradeFailed = "NativeScene_GradeFailed";
    public const string GalleryLoadFailed = "NativeScene_GalleryLoadFailed";
    public const string ImageAdded = "NativeScene_ImageAdded";
    public const string ImageSaveFailed = "NativeScene_ImageSaveFailed";
    public const string InvalidUrl = "NativeScene_InvalidUrl";
    /// <summary>Format: {0} = deleted count.</summary>
    public const string Deleted = "NativeScene_Deleted";
    public const string DeleteFailed = "NativeScene_DeleteFailed";
    public const string PhotoFailed = "NativeScene_PhotoFailed";
    public const string PhotoTooLarge = "NativeScene_PhotoTooLarge";
}

/// <summary>Where the current or a gallery image's bytes stand.</summary>
public enum NativeSceneImageLoad { Loading, Loaded, Failed }

/// <summary>The scene image on the page (source imageUrl / currentSceneId).</summary>
public sealed record NativeSceneImage(string Id, NativeSceneImageLoad Load, byte[]? Bytes);

/// <summary>What is on screen with a picture: the whole of it, the line beside it, or the feedback on the last sentence.</summary>
public enum NativeSceneStep { Look, Write, Feedback }

/// <summary>A gallery tile (source scene-gallery-item).</summary>
public sealed record NativeSceneGalleryItem(
    string Id, NativeSceneImageLoad Load, byte[]? Bytes, bool IsCurrent, bool IsChecked)
{
    public string AccessibilityId => $"{NativeSceneAccess.GalleryItem}.{Id}";

    /// <summary>The image's 1-based position in the gallery, for its spoken label (IDs are GUIDs).</summary>
    public int Number { get; init; }
}

/// <summary>The gallery overlay (source showGallery block).</summary>
public sealed record NativeSceneGallery(
    bool IsLoading,
    ImmutableArray<NativeSceneGalleryItem> Items,
    bool IsSelecting,
    int SelectedCount,
    string NewImageUrl,
    bool IsSaving)
{
    public bool CanAddUrl => !IsSaving && !string.IsNullOrWhiteSpace(NewImageUrl);

    public bool CanDelete => !IsSaving && IsSelecting && SelectedCount > 0;
}

/// <summary>
/// Phases: Loading (first scene), Ready (an image is current), Summary (the
/// finish of a picture), Empty (no image: Your pictures / Go Back), Blocked (owner absent/changed or launch
/// refused). Destination becomes TodaysPlan after Back.
/// </summary>
public sealed record NativeSceneState(
    NativePhase Phase,
    NativeDestination Destination = NativeDestination.Activity,
    NativeSceneImage? Image = null,
    NativeSceneStep Step = NativeSceneStep.Look,
    ImmutableArray<WrittenSentence> Sentences = default,
    string TargetLanguage = "",
    string Draft = "",
    bool IsGrading = false,
    NativeSceneGallery? Gallery = null,
    ImmutableArray<NativeMessage> Notices = default,
    string? ErrorKey = null,
    bool HasPendingSync = false)
{
    public int WrittenCount => Sentences.IsDefault ? 0 : Sentences.Length;

    public WrittenSentence? Feedback => Phase == NativePhase.Ready && Step == NativeSceneStep.Feedback && WrittenCount > 0 ? Sentences[^1] : null;

    public bool IsWriting => Phase == NativePhase.Ready && Step == NativeSceneStep.Write;

    /// <summary>The sentence on screen, from 1.</summary>
    public int Number => WrittenCount + (Feedback is null ? 1 : 0);

    /// <summary>There is a picture to write about, also while it is still coming.</summary>
    public bool CanWrite => Phase == NativePhase.Ready && Image is not null && !IsGrading;

    public bool CanFinish => Phase == NativePhase.Ready && WrittenCount > 0 && !IsGrading;

    public bool CanGrade => IsWriting && Image is not null && !IsGrading
        && !string.IsNullOrWhiteSpace(Draft);

    /// <summary>A grade in flight keeps the scene: new scene and gallery switching wait for it.</summary>
    public bool CanChangeScene => Phase is NativePhase.Ready or NativePhase.Empty or NativePhase.Summary
        && !IsGrading;
}

/// <summary>
/// AI port for Describe a Scene: the source TeacherService.GradeDescription
/// (GradeMyDescription template, Reasoning tier, minimal effort) through the
/// owner-bound native gateway.
/// </summary>
public interface INativeSceneAi
{
    Task<GradeResponse?> GradeAsync(string owner, string description, string sceneDescription,
        string targetLanguage, string nativeLanguage, CancellationToken cancellationToken);
}

/// <summary>Bytes chosen in the system photo picker (iOS PhotosPicker, Android PickVisualMedia).</summary>
public sealed record NativeScenePickedPhoto(byte[] Data, string MimeType);

/// <summary>
/// The owner's scene image gallery (source SceneImageService) plus image
/// bytes. SceneImage has no owner column and is not in the synced set; on a
/// native device it lives in the owner's own SQLite file, so every call names
/// the owner and refuses an absent or inactive one.
/// </summary>
public interface INativeSceneImageStore
{
    Task<IReadOnlyList<SceneImage>> ListAsync(string owner, CancellationToken cancellationToken);

    Task<SceneImage?> GetRandomAsync(string owner, CancellationToken cancellationToken);

    Task<SceneImage?> AddUrlAsync(string owner, string url, CancellationToken cancellationToken);

    Task<SceneImage?> AddPhotoAsync(string owner, NativeScenePickedPhoto photo,
        CancellationToken cancellationToken);

    /// <summary>Deletes the owner's rows (and their local photo files); returns the rows deleted.</summary>
    Task<int> DeleteAsync(string owner, IReadOnlyCollection<string> ids, CancellationToken cancellationToken);

    Task<byte[]?> LoadBytesAsync(string owner, SceneImage image, CancellationToken cancellationToken);
}
