using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// The reviewed starter words, for the start without tapped words and for Study's Quick Start on the web. Only languages with a vetted set have one (Korean today);
/// every other language gets null, so no learner is handed words in a language other than the one
/// their resource is tagged with.
/// </summary>
public static class StarterPack
{
    public static List<VocabularyWord>? ForLanguage(string? targetLanguage) =>
        string.Equals(targetLanguage?.Trim(), "Korean", StringComparison.OrdinalIgnoreCase)
            ? Korean(targetLanguage!.Trim())
            : null;

    private static List<VocabularyWord> Korean(string targetLanguage) =>
    [
            new() { TargetLanguageTerm = "안녕하세요", NativeLanguageTerm = "Hello", Language = targetLanguage, Tags = "greeting" },
            new() { TargetLanguageTerm = "감사합니다", NativeLanguageTerm = "Thank you", Language = targetLanguage, Tags = "greeting" },
            new() { TargetLanguageTerm = "네", NativeLanguageTerm = "Yes", Language = targetLanguage, Tags = "basic" },
            new() { TargetLanguageTerm = "아니요", NativeLanguageTerm = "No", Language = targetLanguage, Tags = "basic" },
            new() { TargetLanguageTerm = "물", NativeLanguageTerm = "Water", Language = targetLanguage, Tags = "food" },
            new() { TargetLanguageTerm = "밥", NativeLanguageTerm = "Rice / Meal", Language = targetLanguage, Tags = "food" },
            new() { TargetLanguageTerm = "사람", NativeLanguageTerm = "Person", Language = targetLanguage, Tags = "people" },
            new() { TargetLanguageTerm = "친구", NativeLanguageTerm = "Friend", Language = targetLanguage, Tags = "people" },
            new() { TargetLanguageTerm = "학교", NativeLanguageTerm = "School", Language = targetLanguage, Tags = "places" },
            new() { TargetLanguageTerm = "집", NativeLanguageTerm = "House / Home", Language = targetLanguage, Tags = "places" },
            new() { TargetLanguageTerm = "좋아요", NativeLanguageTerm = "Good / I like it", Language = targetLanguage, Tags = "adjective" },
            new() { TargetLanguageTerm = "많이", NativeLanguageTerm = "A lot / Much", Language = targetLanguage, Tags = "adverb" },
            new() { TargetLanguageTerm = "지금", NativeLanguageTerm = "Now", Language = targetLanguage, Tags = "time" },
            new() { TargetLanguageTerm = "오늘", NativeLanguageTerm = "Today", Language = targetLanguage, Tags = "time" },
            new() { TargetLanguageTerm = "내일", NativeLanguageTerm = "Tomorrow", Language = targetLanguage, Tags = "time" },
            new() { TargetLanguageTerm = "먹다", NativeLanguageTerm = "To eat", Language = targetLanguage, Tags = "verb" },
            new() { TargetLanguageTerm = "가다", NativeLanguageTerm = "To go", Language = targetLanguage, Tags = "verb" },
            new() { TargetLanguageTerm = "오다", NativeLanguageTerm = "To come", Language = targetLanguage, Tags = "verb" },
            new() { TargetLanguageTerm = "하다", NativeLanguageTerm = "To do", Language = targetLanguage, Tags = "verb" },
            new() { TargetLanguageTerm = "보다", NativeLanguageTerm = "To see / To watch", Language = targetLanguage, Tags = "verb" },
    ];
}
