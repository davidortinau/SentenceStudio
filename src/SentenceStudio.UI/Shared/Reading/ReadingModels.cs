using SentenceStudio.Shared.Models;

namespace SentenceStudio.WebUI.Shared.Reading;

/// <summary>
/// One piece of a sentence as drawn: a word that can be tapped (the resource's own word carries
/// it), or the space and punctuation between words.
/// </summary>
public sealed record ReadingToken(int Id, int Sentence, string Text, bool IsWord,
    VocabularyWord? Vocabulary, bool IsFocus)
{
    public string TestId => $"reading-word-{Id}";
}

public enum ReadingTranslationStatus
{
    Loading,
    Shown,
    Failed,
}

/// <summary>A line's or a paragraph's translation while it is shown.</summary>
public sealed record ReadingBlockTranslation(ReadingTranslationStatus Status, string Text = "");

/// <summary>The word panel: the chosen word, its meaning, where it is in the text and whether it is the learner's.</summary>
public sealed record ReadingWordView(
    string Word,
    string Definition,
    bool IsTranslating,
    bool IsUnavailable,
    bool IsInVocabulary,
    VocabularyStage? Stage,
    bool IsSaving,
    bool CanSave,
    string Context,
    string ContextTranslation,
    bool CanHear,
    bool IsSpeaking);

/// <summary>A word looked up this visit.</summary>
public sealed record ReadingLookupView(string Word, string Definition);
