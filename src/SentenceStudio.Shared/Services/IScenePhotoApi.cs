namespace SentenceStudio.Services;

/// <summary>
/// The API's scene photo routes (<c>/api/media/scene-images/{id}</c>) for a client that keeps no
/// photos of its own: the web reads and removes the learner's stored photos through them. The
/// learner is the one signed in; the API never serves or removes another learner's photo.
/// </summary>
public interface IScenePhotoApi
{
    /// <summary>The photo and its content type, or null when the learner has no such photo.</summary>
    Task<(byte[] Content, string ContentType)?> GetAsync(string id, CancellationToken cancellationToken);

    /// <summary>Removes the learner's row and its photo. Throws when the API did not.</summary>
    Task DeleteAsync(string id, CancellationToken cancellationToken);
}
