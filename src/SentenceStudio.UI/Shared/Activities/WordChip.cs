namespace SentenceStudio.WebUI.Shared.Activities;

/// <summary>A word to tap. A used one is dimmed with a dashed line; one that can be removed has a cross.</summary>
/// <param name="Id">Its element and test ID.</param>
/// <param name="Spoken">Its accessible name; the word itself when null.</param>
public sealed record WordChip(string Id, string Text, string? Spoken = null, bool Used = false, bool Removes = false);
