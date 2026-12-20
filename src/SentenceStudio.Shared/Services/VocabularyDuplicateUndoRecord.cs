using System.Text.Json;
using System.Text.Json.Serialization;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// What a duplicate decision changed, kept so the learner can undo it (stored as JSON in
/// <see cref="SentenceStudio.Shared.Models.VocabularyDuplicateDecision.Before"/>; contract in
/// docs/sync-all-tables-plan.md, "Duplicate decisions"). <see cref="Words"/> are the copies as
/// they were before: for a merge every copy it took (the keeper and the copies merged into it),
/// for a kept-apart decision the copies whose meaning or language it clarified.
/// <see cref="After"/> are the changed words as the decision left them (the keeper of a merge,
/// the clarified copies): Undo puts a field back only while it still has that value, so an edit
/// the learner made since is kept.
/// </summary>
public sealed record VocabularyDuplicateUndoRecord(IReadOnlyList<VocabularyDuplicateWordSnapshot> Words,
    IReadOnlyList<VocabularyDuplicateWordSnapshot>? After = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        TypeInfoResolver = SharedJsonContext.Default,
    };

    public string ToJson() => JsonSerializer.Serialize(this, SharedJsonContext.Info<VocabularyDuplicateUndoRecord>(Json));

    /// <summary>The record, or null when <paramref name="json"/> is empty or not one.</summary>
    public static VocabularyDuplicateUndoRecord? FromJson(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return null;
        try
        {
            return JsonSerializer.Deserialize(json, SharedJsonContext.Info<VocabularyDuplicateUndoRecord>(Json));
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

/// <summary>
/// One word's fields before a duplicate decision changed it, and the learner's resources that
/// held it. <see cref="LexicalUnitType"/> is the enum's name and <see cref="PartOfSpeech"/> the
/// canonical token (<see cref="SentenceStudio.Shared.Models.VocabularyPartOfSpeechTokens"/>).
/// </summary>
public sealed record VocabularyDuplicateWordSnapshot(
    string Id, string? TargetLanguageTerm, string? NativeLanguageTerm, string? Lemma, string? Language,
    string? Tags, string? MnemonicText, string? MnemonicImageUri, string? AudioPronunciationUri,
    string LexicalUnitType, string? PartOfSpeech, DateTime CreatedAt, IReadOnlyList<string> ResourceIds);

/// <summary>
/// What a duplicate decision does to a word's fields and what its Undo puts back, the same on the
/// server and on a device that decides offline.
/// </summary>
public static class VocabularyDuplicateFields
{
    /// <summary>The word as an undo record holds it, with the learner's resources that hold it.</summary>
    public static VocabularyDuplicateWordSnapshot Snapshot(VocabularyWord word, IReadOnlyList<string> resourceIds) =>
        new(word.Id, word.TargetLanguageTerm, word.NativeLanguageTerm, word.Lemma, word.Language, word.Tags,
            word.MnemonicText, word.MnemonicImageUri, word.AudioPronunciationUri, word.LexicalUnitType.ToString(),
            word.PartOfSpeech is { } partOfSpeech ? VocabularyPartOfSpeechTokens.ToToken(partOfSpeech) : null,
            word.CreatedAt, resourceIds);

    /// <summary>True when the decision's meaning or language (null or blank keeps the word's own) differs.</summary>
    public static bool Changes(VocabularyWord word, string? meaning, string? language) =>
        (!string.IsNullOrWhiteSpace(meaning) && !string.Equals(word.NativeLanguageTerm?.Trim(), meaning.Trim(), StringComparison.Ordinal))
        || (!string.IsNullOrWhiteSpace(language) && !string.Equals(word.Language?.Trim(), language.Trim(), StringComparison.Ordinal));

    /// <summary>Gives the word the decision's meaning and language; true when it changed.</summary>
    public static bool Clarify(VocabularyWord word, string? meaning, string? language)
    {
        if (!Changes(word, meaning, language))
            return false;
        if (!string.IsNullOrWhiteSpace(meaning))
            word.NativeLanguageTerm = meaning.Trim();
        if (!string.IsNullOrWhiteSpace(language))
            word.Language = language.Trim();
        word.UpdatedAt = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Puts back every field the decision changed (<paramref name="after"/> differs from
    /// <paramref name="before"/>) that still has the decision's value, so an edit the learner made
    /// since is kept. True when a field changed.
    /// </summary>
    public static bool RestoreUnchanged(VocabularyWord word, VocabularyDuplicateWordSnapshot before,
        VocabularyDuplicateWordSnapshot after)
    {
        var changed = false;
        void Put<T>(T current, T decided, T original, Action<T> set)
        {
            if (EqualityComparer<T>.Default.Equals(current, decided) && !EqualityComparer<T>.Default.Equals(current, original))
            {
                set(original);
                changed = true;
            }
        }
        Put(word.TargetLanguageTerm, after.TargetLanguageTerm, before.TargetLanguageTerm, value => word.TargetLanguageTerm = value);
        Put(word.NativeLanguageTerm, after.NativeLanguageTerm, before.NativeLanguageTerm, value => word.NativeLanguageTerm = value);
        Put(word.Lemma, after.Lemma, before.Lemma, value => word.Lemma = value);
        Put(word.Language, after.Language, before.Language, value => word.Language = value);
        Put(word.Tags, after.Tags, before.Tags, value => word.Tags = value);
        Put(word.MnemonicText, after.MnemonicText, before.MnemonicText, value => word.MnemonicText = value);
        Put(word.MnemonicImageUri, after.MnemonicImageUri, before.MnemonicImageUri, value => word.MnemonicImageUri = value);
        Put(word.AudioPronunciationUri, after.AudioPronunciationUri, before.AudioPronunciationUri,
            value => word.AudioPronunciationUri = value);
        Put(word.LexicalUnitType.ToString(), after.LexicalUnitType, before.LexicalUnitType,
            value => word.LexicalUnitType = Enum.TryParse<LexicalUnitType>(value, out var kind) ? kind : LexicalUnitType.Unknown);
        Put(word.PartOfSpeech is { } partOfSpeech ? VocabularyPartOfSpeechTokens.ToToken(partOfSpeech) : null,
            after.PartOfSpeech, before.PartOfSpeech, value => word.PartOfSpeech = VocabularyPartOfSpeechTokens.FromToken(value));
        if (changed)
            word.UpdatedAt = DateTime.UtcNow;
        return changed;
    }

    /// <summary>A word made again from its snapshot (an undone merge's removed copy).</summary>
    public static void Fill(VocabularyWord word, VocabularyDuplicateWordSnapshot snapshot)
    {
        word.TargetLanguageTerm = snapshot.TargetLanguageTerm;
        word.NativeLanguageTerm = snapshot.NativeLanguageTerm;
        word.Lemma = snapshot.Lemma;
        word.Language = snapshot.Language;
        word.Tags = snapshot.Tags;
        word.MnemonicText = snapshot.MnemonicText;
        word.MnemonicImageUri = snapshot.MnemonicImageUri;
        word.AudioPronunciationUri = snapshot.AudioPronunciationUri;
        word.LexicalUnitType = Enum.TryParse<LexicalUnitType>(snapshot.LexicalUnitType, out var kind) ? kind : LexicalUnitType.Unknown;
        word.PartOfSpeech = VocabularyPartOfSpeechTokens.FromToken(snapshot.PartOfSpeech);
        word.UpdatedAt = DateTime.UtcNow;
    }
}
