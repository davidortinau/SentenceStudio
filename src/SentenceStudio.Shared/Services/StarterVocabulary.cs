using Scriban;
using SentenceStudio.Abstractions;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// The starter words the AI writes for a language (the prompt every client uses), the same on the
/// web and on a device: each word once, with both terms, tagged with the language and not saved.
/// </summary>
public static class StarterVocabulary
{
    public static async Task<List<VocabularyWord>> GenerateAsync(
        AiService ai, IFileSystemService files, string nativeLanguage, string targetLanguage,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nativeLanguage);
        ArgumentException.ThrowIfNullOrWhiteSpace(targetLanguage);
        string prompt;
        await using (var stream = await files.OpenAppPackageFileAsync("GetStarterVocabulary.scriban-txt").ConfigureAwait(false))
        using (var reader = new StreamReader(stream))
        {
            prompt = await Template.Parse(await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false))
                .RenderPromptAsync(new PromptModel { ["native_language"] = nativeLanguage, ["target_language"] = targetLanguage })
                .ConfigureAwait(false);
        }
        var response = await ai.SendPrompt<string>(prompt, cancellationToken).ConfigureAwait(false);
        return Parse(response, targetLanguage);
    }

    /// <summary>The words in an AI answer: both terms present, each target term once, trimmed.</summary>
    public static List<VocabularyWord> Parse(string? response, string targetLanguage)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        return VocabularyWord.ParseVocabularyWords(response ?? string.Empty)
            .Where(word => !string.IsNullOrWhiteSpace(word.TargetLanguageTerm)
                && !string.IsNullOrWhiteSpace(word.NativeLanguageTerm)
                && seen.Add(word.TargetLanguageTerm.Trim()))
            .Select(word =>
            {
                word.TargetLanguageTerm = word.TargetLanguageTerm!.Trim();
                word.NativeLanguageTerm = word.NativeLanguageTerm!.Trim();
                word.Language = targetLanguage;
                return word;
            })
            .ToList();
    }
}
