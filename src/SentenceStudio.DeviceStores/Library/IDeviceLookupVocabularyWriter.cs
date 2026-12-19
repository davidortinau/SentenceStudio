using SentenceStudio.Data;

namespace SentenceStudio.Native.Device.Library;

/// <summary>
/// Adds a looked-up word to one of the learner's resources, for
/// <see cref="DeviceVocabularyLookupRepository.AddToVocabularyAsync"/>. The host answers it with its
/// device resource store, which owns the vocabulary write rules.
/// </summary>
public interface IDeviceLookupVocabularyWriter
{
    Task<ResourceVocabularyWriteStatus> AddWordAsync(string owner, string resourceId, string targetTerm,
        string nativeTerm, string? language, CancellationToken cancellationToken);
}
