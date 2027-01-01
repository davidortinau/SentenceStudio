using System.Collections.Immutable;
using Scriban;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Services.DTOs;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

public sealed partial class DeviceResourceStore
{
    // What asks the AI as the owner through the owner-bound gateway (no key on the device) and then
    // saves with the device writes above.

    private readonly SemaphoreSlim _starterGate = new(1, 1);

    public async Task<NativeResourceCreateResult> CreateStarterAsync(string owner, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            return new(NativeResourceMutationResult.NotFoundOrForbidden);
        await _starterGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var (profile, exists) = await ReadAsync<((string? Native, string? Target)? Profile, bool Exists)>(owner,
                (null, false), async connection =>
                {
                    var languages = await connection.FirstOrDefaultAsync(
                        "SELECT \"NativeLanguage\", \"TargetLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
                        r => ((string?)r.StrOrNull("NativeLanguage"), (string?)r.StrOrNull("TargetLanguage")),
                        cancellationToken, ("@owner", owner)).ConfigureAwait(false);
                    var starter = languages.Item2 is { Length: > 0 } target && await connection.ExistsAsync(
                        """
                        SELECT 1 FROM "LearningResource" WHERE "UserProfileId" = @owner AND "Tags" LIKE '%starter%'
                          AND "Language" = @language
                        """, cancellationToken, ("@owner", owner), ("@language", target)).ConfigureAwait(false);
                    return ((languages.Item1 is null && languages.Item2 is null ? default((string?, string?)?) : languages),
                        starter);
                }, cancellationToken).ConfigureAwait(false);
            if (profile is null)
                return new(NativeResourceMutationResult.NotFoundOrForbidden);
            if (string.IsNullOrWhiteSpace(profile.Value.Native))
                return new(NativeResourceMutationResult.Invalid, ErrorKey: "Resources_SetNativeLanguage");
            if (string.IsNullOrWhiteSpace(profile.Value.Target))
                return new(NativeResourceMutationResult.Invalid, ErrorKey: "NativeResources_SetTargetLanguage");
            var targetLanguage = profile.Value.Target!;
            if (exists)
                return new(NativeResourceMutationResult.AlreadyPresent, ErrorKey: "Resources_StarterExists");

            var response = await AskForStarterAsync(owner, profile.Value.Native!, targetLanguage, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (!IsActiveOwner(owner))
                return new(NativeResourceMutationResult.NotFoundOrForbidden);
            if (string.IsNullOrWhiteSpace(response))
                return new(NativeResourceMutationResult.Failed, ErrorKey: "NativeResources_StarterFailed");
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rows = VocabularyWord.ParseVocabularyWords(response)
                .Where(word => !string.IsNullOrWhiteSpace(word.TargetLanguageTerm)
                    && !string.IsNullOrWhiteSpace(word.NativeLanguageTerm) && seen.Add(word.TargetLanguageTerm.Trim()))
                .Select(word => new NativeResourceVocabularyRow(word.Id, word.TargetLanguageTerm!.Trim(),
                    word.NativeLanguageTerm!.Trim(),
                    VocabularyClassificationRules.ClassifyHeuristic(word.TargetLanguageTerm!, word.Tags),
                    Language: targetLanguage))
                .ToImmutableArray();
            if (rows.IsDefaultOrEmpty)
                return new(NativeResourceMutationResult.Failed, ErrorKey: "NativeResources_StarterFailed");
            return await CreateAsync(owner, new NativeResourceDraft("Sentence Studio Starter Vocabulary",
                $"Starter vocabulary for learning {targetLanguage}", "starter,vocabulary",
                MediaType: "Vocabulary List", Language: targetLanguage, StagedVocabulary: rows), cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            _starterGate.Release();
        }
    }

    private async Task<string> AskForStarterAsync(
        string owner, string nativeLanguage, string targetLanguage, CancellationToken cancellationToken)
    {
        var ai = gateway ?? throw new InvalidOperationException(
            "Native resource starter requires an owner-bound AI gateway.");
        var prompt = await RenderPromptAsync("GetStarterVocabulary.scriban-txt",
            new PromptModel { ["native_language"] = nativeLanguage, ["target_language"] = targetLanguage }, cancellationToken)
            .ConfigureAwait(false);
        return await ai.SendPromptAsync<string>(owner, prompt, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The start's starter words, asked for as the owner and not saved here.</summary>
    async Task<IReadOnlyList<VocabularyWord>> SentenceStudio.Services.Starting.IStarterWordWriter.WriteAsync(
        string owner, string nativeLanguage, string targetLanguage, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("Starter words are written only for the signed-in learner.");
        return StarterVocabulary.Parse(
            await AskForStarterAsync(owner, nativeLanguage, targetLanguage, cancellationToken).ConfigureAwait(false), targetLanguage);
    }

    public async Task<IReadOnlyList<NativeResourceVocabularyRow>> GenerateVocabularyAsync(
        string owner, string resourceId, CancellationToken cancellationToken) =>
        (await GenerateCoreAsync(owner, resourceId, null, cancellationToken).ConfigureAwait(false)).Words;

    public Task<NativeResourceGeneratedVocabulary> GenerateVocabularyFromDraftAsync(
        string owner, string resourceId, NativeResourceDraft draft, CancellationToken cancellationToken) =>
        GenerateCoreAsync(owner, resourceId, draft ?? throw new ArgumentNullException(nameof(draft)), cancellationToken);

    private async Task<NativeResourceGeneratedVocabulary> GenerateCoreAsync(
        string owner, string resourceId, NativeResourceDraft? draft, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("Vocabulary generation requires an active owner.");
        var (resource, profile) = await ReadAsync<((string? Transcript, string? Language)?, (string? Native, string? Target))>(
            owner, (null, (null, null)), async connection =>
            {
                var row = await connection.FirstOrDefaultAsync(
                    """
                    SELECT "Transcript", "Language" FROM "LearningResource"
                    WHERE "Id" = @id AND "UserProfileId" = @owner AND "IsSmartResource" = 0
                    """, r => ((string?)r.StrOrNull("Transcript"), (string?)r.StrOrNull("Language")), cancellationToken,
                    ("@id", resourceId), ("@owner", owner)).ConfigureAwait(false);
                var languages = await connection.FirstOrDefaultAsync(
                    "SELECT \"NativeLanguage\", \"TargetLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner",
                    r => ((string?)r.StrOrNull("NativeLanguage"), (string?)r.StrOrNull("TargetLanguage")),
                    cancellationToken, ("@owner", owner)).ConfigureAwait(false);
                return (row.Item1 is null && row.Item2 is null ? default((string?, string?)?) : row, languages);
            }, cancellationToken).ConfigureAwait(false);
        var transcript = draft is null ? resource?.Transcript : draft.Transcript;
        if (resource is null || string.IsNullOrWhiteSpace(transcript))
            throw new InvalidOperationException("Vocabulary generation needs an owned editable resource with transcript.");
        if (string.IsNullOrWhiteSpace(profile.Native))
            throw new InvalidOperationException("Vocabulary generation needs a configured native language.");
        var targetLanguage = draft is null ? resource.Value.Language : draft.Language;
        if (string.IsNullOrWhiteSpace(targetLanguage))
            targetLanguage = profile.Target;
        if (string.IsNullOrWhiteSpace(targetLanguage))
            throw new InvalidOperationException("Vocabulary generation needs a configured target language.");

        var ai = gateway ?? throw new InvalidOperationException(
            "Native resource generation requires an owner-bound AI gateway.");
        var prompt = await RenderPromptAsync("ExtractNativeResourceVocabulary.scriban-txt",
            new PromptModel { ["native_language"] = profile.Native, ["target_language"] = targetLanguage, ["transcript"] = transcript },
            cancellationToken).ConfigureAwait(false);
        var generated = await ai.SendPromptAsync<VocabularyExtractionResponse>(owner, prompt, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("Vocabulary owner changed during generation.");
        if (generated?.Vocabulary is not { Count: > 0 })
            throw new InvalidOperationException("Vocabulary generation returned no usable words.");

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows = new List<NativeResourceVocabularyRow>();
        foreach (var item in generated.Vocabulary)
        {
            var word = item.ToVocabularyWord(targetLanguage);
            var target = word.TargetLanguageTerm?.Trim();
            var native = word.NativeLanguageTerm?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(target))
                continue;
            if (!IsLatinScriptLanguage(targetLanguage))
            {
                var targetIsLatin = IsLikelyLatinScript(target);
                var nativeIsLatin = IsLikelyLatinScript(native);
                if (targetIsLatin && !nativeIsLatin)
                    (target, native) = (native, target);
                else if (targetIsLatin && nativeIsLatin)
                    continue;
            }
            if (!seen.Add(target))
                continue;
            rows.Add(new NativeResourceVocabularyRow(Guid.NewGuid().ToString(), target, native,
                word.LexicalUnitType == LexicalUnitType.Unknown
                    ? VocabularyClassificationRules.ClassifyHeuristic(target, word.Tags)
                    : word.LexicalUnitType,
                word.Tags, string.IsNullOrWhiteSpace(word.Language) ? targetLanguage : word.Language, word.Lemma,
                word.PartOfSpeech));
        }
        return new(rows, generated.Vocabulary.Count, generated.Vocabulary.Count - rows.Count);
    }

    public async Task<VocabularyTranslationCheckResult?> CheckOwnedTranslationAsync(
        string owner, string targetTerm, string nativeTerm, string targetLanguage, CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("A translation check requires an active owner.");
        var ai = gateway ?? throw new InvalidOperationException(
            "Native translation checks require an owner-bound AI gateway.");
        var nativeLanguage = await ReadAsync(owner, "English",
            connection => NativeLanguageAsync(connection, owner, cancellationToken), cancellationToken).ConfigureAwait(false);
        var prompt = VocabularyTranslationCheck.BuildPrompt(targetTerm, nativeTerm, targetLanguage, nativeLanguage);
        var reply = await ai.SendPromptAsync<TranslationCheckDto>(owner, prompt, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("Translation check owner changed during the check.");
        return VocabularyTranslationCheck.ToResult(reply, nativeTerm);
    }

    private static async Task<string> RenderPromptAsync(string name, PromptModel context, CancellationToken cancellationToken)
    {
        using var stream = typeof(DeviceResourceStore).Assembly.GetManifestResourceStream(
            "SentenceStudio.Native.Prompts." + name)
            ?? throw new FileNotFoundException("Native resource prompt is missing.", name);
        using var reader = new StreamReader(stream);
        var template = Template.Parse(await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false));
        if (template.HasErrors)
            throw new InvalidOperationException("Native resource prompt failed to parse.");
        return await template.RenderPromptAsync(context).ConfigureAwait(false);
    }

    private static bool IsLikelyLatinScript(string text)
    {
        var latin = 0;
        var letters = 0;
        foreach (var character in text)
        {
            if (!char.IsLetter(character))
                continue;
            letters++;
            if (character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= 'À' and <= 'ɏ')
                latin++;
        }
        return letters > 0 && latin * 5 > letters * 4;
    }

    private static bool IsLatinScriptLanguage(string language)
    {
        var normalized = language.Split('(')[0].Trim();
        return new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "English", "Spanish", "French", "German", "Italian", "Portuguese", "Dutch", "Swedish", "Norwegian",
            "Danish", "Finnish", "Polish", "Czech", "Romanian", "Hungarian", "Turkish", "Vietnamese", "Indonesian",
            "Malay", "Tagalog", "Swahili",
        }.Contains(normalized);
    }
}
