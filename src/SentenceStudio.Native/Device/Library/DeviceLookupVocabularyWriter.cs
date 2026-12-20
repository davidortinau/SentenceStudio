using SentenceStudio.Data;

namespace SentenceStudio.Native.Device.Library;

/// <summary>The native heads' lookup-to-vocabulary write: the device resource store's.</summary>
public sealed class DeviceLookupVocabularyWriter(DeviceResourceStore resources) : IDeviceLookupVocabularyWriter
{
    public async Task<ResourceVocabularyWriteStatus> AddWordAsync(string owner, string resourceId, string targetTerm,
        string nativeTerm, string? language, CancellationToken cancellationToken) =>
        await resources.CreateVocabularyAsync(owner, resourceId,
                new NativeResourceVocabularyRow(string.Empty, targetTerm, nativeTerm), language!, cancellationToken)
            .ConfigureAwait(false) switch
        {
            NativeResourceMutationResult.Success => ResourceVocabularyWriteStatus.Success,
            NativeResourceMutationResult.AlreadyPresent => ResourceVocabularyWriteStatus.AlreadyPresent,
            NativeResourceMutationResult.SmartReadOnly => ResourceVocabularyWriteStatus.SmartReadOnly,
            NativeResourceMutationResult.Invalid => ResourceVocabularyWriteStatus.Invalid,
            _ => ResourceVocabularyWriteStatus.NotFoundOrForbidden,
        };
}
