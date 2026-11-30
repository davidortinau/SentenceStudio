using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Services;
using SentenceStudio.Services.DTOs;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// The word editor's Check Translation (issue 495): the shared prompt, sent as the active owner
/// through the owner-bound gateway (no key on the device). It reads and writes no rows: the
/// terms are the editor's, and a suggestion is saved only by the word's own Save.
/// </summary>
public sealed partial class NativeResourceStore
{
    public async Task<VocabularyTranslationCheckResult?> CheckOwnedTranslationAsync(
        string owner, string targetTerm, string nativeTerm, string targetLanguage,
        string nativeLanguage, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("A translation check requires an active owner.");
        using var scope = scopes.CreateScope();
        var gateway = scope.ServiceProvider.GetService<IOwnerBoundNativeAiGateway>()
            ?? throw new InvalidOperationException(
                "Native translation checks require an owner-bound AI gateway.");
        var prompt = VocabularyTranslationCheck.BuildPrompt(
            targetTerm, nativeTerm, targetLanguage, nativeLanguage);
        var reply = await gateway.SendPromptAsync<TranslationCheckDto>(
            owner, prompt, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("Translation check owner changed during the check.");
        return VocabularyTranslationCheck.ToResult(reply, nativeTerm);
    }
}
