using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native;

/// <summary>The Scene gallery's rows; the native heads' NativeSceneImageStore adds the files and downloads.</summary>
public interface INativeSceneImageRows
{
    /// <summary>The owner's images and those saved before images had an owner, by ID.</summary>
    Task<IReadOnlyList<SceneImage>> ListAsync(string owner, CancellationToken cancellationToken);

    /// <summary>Saves a new image for the owner and returns the stored copy.</summary>
    Task<SceneImage> AddAsync(string owner, SceneImage image, CancellationToken cancellationToken);

    /// <summary>
    /// Removes the owner's images with these IDs; returns the rows removed. <paramref name="stillOwner"/>
    /// is asked after the rows are found and before any is removed; false removes nothing.
    /// </summary>
    Task<IReadOnlyList<SceneImage>> DeleteAsync(
        string owner, IReadOnlyCollection<string> ids, Func<bool> stillOwner, CancellationToken cancellationToken);
}
