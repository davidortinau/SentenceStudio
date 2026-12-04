using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.DTOs;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// The word editor's Check Translation (issue 495): the shared prompt, sent as the active owner
/// through the owner-bound gateway (no key on the device). The learner's own language is the
/// one in the owner's profile, English only when it has none. It writes no rows: the terms are
/// the editor's, and a suggestion is saved only by the word's own Save.
/// </summary>
public sealed partial class NativeResourceStore
{
    public async Task<VocabularyTranslationCheckResult?> CheckOwnedTranslationAsync(
        string owner, string targetTerm, string nativeTerm, string targetLanguage,
        CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("A translation check requires an active owner.");
        using var scope = scopes.CreateScope();
        var gateway = scope.ServiceProvider.GetService<IOwnerBoundNativeAiGateway>()
            ?? throw new InvalidOperationException(
                "Native translation checks require an owner-bound AI gateway.");
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var nativeLanguage = await OwnerNativeLanguageAsync(db, owner, cancellationToken);
        var prompt = VocabularyTranslationCheck.BuildPrompt(
            targetTerm, nativeTerm, targetLanguage, nativeLanguage);
        var reply = await gateway.SendPromptAsync<TranslationCheckDto>(
            owner, prompt, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("Translation check owner changed during the check.");
        return VocabularyTranslationCheck.ToResult(reply, nativeTerm);
    }

    /// <summary>The learner's own language: the one in the owner's profile, English when it has none.</summary>
    private static async Task<string> OwnerNativeLanguageAsync(
        ApplicationDbContext db, string owner, CancellationToken cancellationToken)
    {
        var profile = await db.UserProfiles.AsNoTracking().Where(user => user.Id == owner)
            .Select(user => new { user.NativeLanguage })
            .SingleOrDefaultAsync(cancellationToken);
        return string.IsNullOrWhiteSpace(profile?.NativeLanguage)
            ? "English" : profile.NativeLanguage.Trim();
    }
}
