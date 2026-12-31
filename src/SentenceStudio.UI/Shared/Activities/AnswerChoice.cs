namespace SentenceStudio.WebUI.Shared.Activities;

/// <summary>One of the answers to choose from: a word being learned, what it means where that is known, and what it was.</summary>
public sealed record AnswerChoice(string? Word, string? Meaning, bool IsRight, bool IsChosen);
