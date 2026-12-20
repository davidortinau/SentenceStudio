using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;

namespace SentenceStudio.Native.Adapters;

/// <summary>
/// The shared import service's <see cref="IAiService"/>: its text prompts go to the
/// owner-bound gateway for the import's owner. The import uses only text prompts; image and
/// speech requests are not offered here.
/// </summary>
internal sealed class OwnerBoundImportAi(
    string owner, IOwnerBoundNativeAiGateway? gateway, Func<string, bool> isActiveOwner,
    CancellationToken cancellationToken) : IAiService
{
    public async Task<T> SendPrompt<T>(string prompt, AiTier tier = AiTier.Fast,
        string? reasoningEffort = null)
    {
        if (gateway is null)
            throw new InvalidOperationException("Content import requires the owner-bound AI gateway.");
        if (reasoningEffort is not null)
            throw new NotSupportedException("Content import prompts use the tier's default effort.");
        if (!isActiveOwner(owner))
            throw new UnauthorizedAccessException("Content import AI requires the current device owner.");
        return (await gateway.SendPromptAsync<T>(owner, prompt, tier, cancellationToken))!;
    }

    public Task<string> SendImage(string imagePath, string prompt) =>
        throw new NotSupportedException("Content import does not send images.");

    public Task<Stream> TextToSpeechAsync(string text, string voice, float speed = 1.0f) =>
        throw new NotSupportedException("Content import does not synthesize speech.");
}

/// <summary>The import prompt templates (AppLib Resources/Raw), embedded in this assembly.</summary>
internal sealed class NativeImportPrompts : IFileSystemService
{
    internal static readonly NativeImportPrompts Instance = new();

    private static readonly HashSet<string> Templates = new(StringComparer.Ordinal)
    {
        "ClassifyImportContent.scriban-txt",
        "ExtractVocabularyFromPhrases.scriban-txt",
        "ExtractVocabularyFromSentences.scriban-txt",
        "ExtractVocabularyFromTranscript.scriban-txt",
        "FreeTextToVocab.scriban-txt",
        "ShareTextToVocab.scriban-txt",
        "TranslateMissingNativeTerms.scriban-txt",
    };

    public string AppDataDirectory =>
        throw new NotSupportedException("Content import reads only its prompt templates.");

    public Task<Stream> OpenAppPackageFileAsync(string filename)
    {
        if (!Templates.Contains(filename))
            throw new FileNotFoundException("Content import prompt is not embedded.", filename);
        var stream = typeof(NativeImportPrompts).Assembly.GetManifestResourceStream(
                "SentenceStudio.Native.Prompts." + filename)
            ?? throw new FileNotFoundException("Content import prompt is missing.", filename);
        return Task.FromResult(stream);
    }
}
