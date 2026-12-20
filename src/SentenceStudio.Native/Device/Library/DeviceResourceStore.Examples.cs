using static SentenceStudio.Native.Device.Library.DeviceLibraryWrites;
using Microsoft.Data.Sqlite;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Services;
using SentenceStudio.Services.DTOs;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Device.Library;

public sealed partial class DeviceResourceStore
{
    // The word editor's example sentences. Only the owner's own sentences on the owner's own word.
    // Each write saves at once and queues a row.upsert (or row.delete) of ExampleSentence.

    private const int MaxExampleLength = NativeExampleSentenceDraft.MaxLength;

    public Task<NativeExampleSentenceResult> AddOwnedExampleAsync(
        string owner, string wordId, NativeExampleSentenceDraft draft, ExampleSentenceSource source,
        bool coreWhenFirst, CancellationToken cancellationToken) =>
        WriteExampleAsync(owner, wordId, async (connection, transaction, owned) =>
        {
            if (Cleaned(draft) is not { } clean || !Enum.IsDefined(source))
                return NativeExampleSentenceStatus.Invalid;
            await InsertExampleAsync(connection, transaction, owner, wordId, clean, source, ExampleSentenceStatus.Curated,
                coreWhenFirst && owned.Count == 0, cancellationToken).ConfigureAwait(false);
            return NativeExampleSentenceStatus.Saved;
        }, cancellationToken);

    public Task<NativeExampleSentenceResult> EditOwnedExampleAsync(
        string owner, string wordId, string exampleId, NativeExampleSentenceDraft draft, CancellationToken cancellationToken) =>
        WriteExampleAsync(owner, wordId, async (connection, transaction, owned) =>
        {
            if (owned.Find(example => example.Id == exampleId) is null)
                return NativeExampleSentenceStatus.NotFoundOrForbidden;
            if (Cleaned(draft) is not { } clean)
                return NativeExampleSentenceStatus.Invalid;
            await UpdateExampleAsync(connection, transaction, owner, exampleId, cancellationToken,
                ("TargetSentence", clean.TargetSentence), ("NativeSentence", clean.NativeSentence),
                ("Register", clean.Register)).ConfigureAwait(false);
            return NativeExampleSentenceStatus.Saved;
        }, cancellationToken);

    public Task<NativeExampleSentenceResult> SetOwnedExampleCoreAsync(
        string owner, string wordId, string exampleId, bool isCore, CancellationToken cancellationToken) =>
        WriteExampleAsync(owner, wordId, async (connection, transaction, owned) =>
        {
            if (owned.Find(example => example.Id == exampleId) is not { } sentence)
                return NativeExampleSentenceStatus.NotFoundOrForbidden;
            // One core example per word, among the owner's own.
            if (isCore)
                foreach (var other in owned.Where(other => other.IsCore && other.Id != exampleId))
                    await UpdateExampleAsync(connection, transaction, owner, other.Id, cancellationToken,
                        ("IsCore", false)).ConfigureAwait(false);
            if (sentence.IsCore != isCore)
                await UpdateExampleAsync(connection, transaction, owner, exampleId, cancellationToken,
                    ("IsCore", isCore)).ConfigureAwait(false);
            return NativeExampleSentenceStatus.Saved;
        }, cancellationToken);

    public Task<NativeExampleSentenceResult> SetOwnedExampleFlagAsync(
        string owner, string wordId, string exampleId, bool isFlagged, CancellationToken cancellationToken) =>
        WriteExampleAsync(owner, wordId, async (connection, transaction, owned) =>
        {
            if (owned.Find(example => example.Id == exampleId) is not { } sentence)
                return NativeExampleSentenceStatus.NotFoundOrForbidden;
            if (sentence.IsFlagged != isFlagged)
                await UpdateExampleAsync(connection, transaction, owner, exampleId, cancellationToken,
                    ("IsFlagged", isFlagged)).ConfigureAwait(false);
            return NativeExampleSentenceStatus.Saved;
        }, cancellationToken);

    public Task<NativeExampleSentenceResult> DeleteOwnedExampleAsync(
        string owner, string wordId, string exampleId, CancellationToken cancellationToken) =>
        WriteExampleAsync(owner, wordId, async (connection, transaction, owned) =>
        {
            if (owned.Find(example => example.Id == exampleId) is null)
                return NativeExampleSentenceStatus.NotFoundOrForbidden;
            await connection.ExecuteAsync(transaction,
                "DELETE FROM \"ExampleSentence\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner", cancellationToken,
                ("@id", exampleId), ("@owner", owner)).ConfigureAwait(false);
            await DeviceOutbox.EnqueueDeleteAsync(connection, transaction, owner, "ExampleSentence", exampleId,
                DateTime.UtcNow, cancellationToken).ConfigureAwait(false);
            return NativeExampleSentenceStatus.Saved;
        }, cancellationToken);

    public Task<IReadOnlyList<NativeExampleSentenceDraft>> SuggestOwnedExamplesAsync(
        string owner, string wordId, string targetLanguage, int count, CancellationToken cancellationToken) =>
        SuggestAsync(owner, wordId, targetLanguage, count, null, cancellationToken);

    public async Task<VocabQuizSentenceHint> CreateOwnedQuizSentenceHintAsync(
        string owner, string wordId, string targetLanguage, string? cefrLevel, CancellationToken cancellationToken)
    {
        var drafts = await SuggestAsync(owner, wordId, targetLanguage, 1, cefrLevel, cancellationToken)
            .ConfigureAwait(false);
        if (drafts.Count == 0 || Cleaned(drafts[0]) is not { } clean)
            throw new InvalidOperationException("The AI returned no usable sample sentence.");
        string? savedId = null;
        var result = await WriteExampleAsync(owner, wordId, async (connection, transaction, _) =>
        {
            // Not curated: the learner has not reviewed it.
            savedId = await InsertExampleAsync(connection, transaction, owner, wordId, clean,
                ExampleSentenceSource.AiGenerated, ExampleSentenceStatus.Suggested, false, cancellationToken)
                .ConfigureAwait(false);
            return NativeExampleSentenceStatus.Saved;
        }, cancellationToken).ConfigureAwait(false);
        if (savedId is null || !result.Saved)
            throw new InvalidOperationException("The sample sentence was not saved.");
        return new VocabQuizSentenceHint(savedId, wordId, clean.TargetSentence);
    }

    /// <summary>
    /// One new sentence of the owner on the owner's own word, as the shared pages save it
    /// (<c>IExampleSentenceStore</c>): returned as stored, or null when refused (not the owner's
    /// word, or blank or too long).
    /// </summary>
    public async Task<ExampleSentence?> CreateOwnedExampleAsync(string owner, string wordId,
        NativeExampleSentenceDraft draft, ExampleSentenceSource source, ExampleSentenceStatus status,
        bool coreWhenFirst, CancellationToken cancellationToken)
    {
        string? savedId = null;
        var result = await WriteExampleAsync(owner, wordId, async (connection, transaction, owned) =>
        {
            if (Cleaned(draft) is not { } clean || !Enum.IsDefined(source) || !Enum.IsDefined(status))
                return NativeExampleSentenceStatus.Invalid;
            savedId = await InsertExampleAsync(connection, transaction, owner, wordId, clean, source, status,
                coreWhenFirst && owned.Count == 0, cancellationToken).ConfigureAwait(false);
            return NativeExampleSentenceStatus.Saved;
        }, cancellationToken).ConfigureAwait(false);
        return result.Saved && savedId is not null
            ? await OwnedExampleAsync(owner, savedId, cancellationToken).ConfigureAwait(false)
            : null;
    }

    /// <summary>The owner's sentences on a word, oldest first; none for another learner's word.</summary>
    public Task<List<ExampleSentence>> OwnedExamplesOfWordAsync(string owner, string wordId,
        CancellationToken cancellationToken) =>
        ReadAsync(owner, new List<ExampleSentence>(), connection => connection.QueryAsync(
            """
            SELECT * FROM "ExampleSentence" WHERE "UserProfileId" = @owner AND "VocabularyWordId" = @word
            ORDER BY "CreatedAt", "Id"
            """, ReadExample, cancellationToken, ("@owner", owner), ("@word", wordId)), cancellationToken);

    /// <summary>One of the owner's sentences; null when it is not theirs.</summary>
    public Task<ExampleSentence?> OwnedExampleAsync(string owner, string exampleId, CancellationToken cancellationToken) =>
        ReadAsync<ExampleSentence?>(owner, null, connection => connection.FirstOrDefaultAsync(
            "SELECT * FROM \"ExampleSentence\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            ReadExample, cancellationToken, ("@id", exampleId), ("@owner", owner)), cancellationToken);

    private async Task<IReadOnlyList<NativeExampleSentenceDraft>> SuggestAsync(
        string owner, string wordId, string targetLanguage, int count, string? cefrLevel,
        CancellationToken cancellationToken)
    {
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("Example suggestions require an active owner.");
        var (word, nativeLanguage) = await ReadAsync<(VocabularyWord?, string)>(owner, (null, "English"),
            async connection => (await OwnedWordAsync(connection, null, owner, wordId, cancellationToken).ConfigureAwait(false),
                await NativeLanguageAsync(connection, owner, cancellationToken).ConfigureAwait(false)), cancellationToken)
            .ConfigureAwait(false);
        if (word is null)
            throw new InvalidOperationException("Example suggestions need one of the owner's words.");
        var ai = gateway ?? throw new InvalidOperationException(
            "Native example suggestions require an owner-bound AI gateway.");
        var prompt = VocabularyExampleGenerationService.BuildPrompt(
            word, nativeLanguage, targetLanguage, count, SpeechRegister.Unspecified, cefrLevel);
        var reply = await ai.SendPromptAsync<GeneratedExampleSentencesDto>(owner, prompt, cancellationToken)
            .ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsActiveOwner(owner))
            throw new UnauthorizedAccessException("Example suggestion owner changed during generation.");
        return VocabularyExampleGenerationService.ToSuggestions(word, reply?.Sentences)
            .Select(suggestion => new NativeExampleSentenceDraft(Clip(suggestion.TargetSentence),
                suggestion.NativeSentence is { } native ? Clip(native) : null, suggestion.Register,
                suggestion.DifficultyLevel))
            .ToArray();
    }

    /// <summary>The learner's own language: the one in the owner's profile, English when it has none.</summary>
    private static async Task<string> NativeLanguageAsync(SqliteConnection connection, string owner,
        CancellationToken cancellationToken)
    {
        var language = await connection.FirstOrDefaultAsync(
            "SELECT \"NativeLanguage\" FROM \"UserProfile\" WHERE \"Id\" = @owner", r => r.StrOrNull("NativeLanguage"),
            cancellationToken, ("@owner", owner)).ConfigureAwait(false);
        return string.IsNullOrWhiteSpace(language) ? "English" : language.Trim();
    }

    /// <summary>
    /// Runs <paramref name="change"/> on the owner's sentences of the owner's word in one write
    /// (nothing is kept when it does not return Saved), then reads them back.
    /// </summary>
    private async Task<NativeExampleSentenceResult> WriteExampleAsync(string owner, string wordId,
        Func<SqliteConnection, SqliteTransaction, List<ExampleSentence>, Task<NativeExampleSentenceStatus>> change,
        CancellationToken cancellationToken)
    {
        static NativeExampleSentenceResult Refused(NativeExampleSentenceStatus status) => new(status, [], string.Empty);
        return await WriteAsync(owner, Refused(NativeExampleSentenceStatus.NotFoundOrForbidden),
            async (connection, transaction) =>
            {
                if (string.IsNullOrWhiteSpace(wordId))
                    return Refused(NativeExampleSentenceStatus.NotFoundOrForbidden);
                var word = await OwnedWordAsync(connection, transaction, owner, wordId, cancellationToken).ConfigureAwait(false);
                if (word is null)
                    return Refused(NativeExampleSentenceStatus.NotFoundOrForbidden);
                var owned = await connection.QueryAsync(transaction,
                    "SELECT * FROM \"ExampleSentence\" WHERE \"UserProfileId\" = @owner AND \"VocabularyWordId\" = @word",
                    ReadExample, cancellationToken, ("@owner", owner), ("@word", wordId)).ConfigureAwait(false);
                var status = await change(connection, transaction, owned).ConfigureAwait(false);
                if (status != NativeExampleSentenceStatus.Saved)
                {
                    // A refused change must leave nothing behind: its writes (none are made before a refusal)
                    // are in this transaction, which commits empty.
                    return Refused(status);
                }
                var examples = await ExampleRowsAsync(connection, transaction, owner, wordId, cancellationToken)
                    .ConfigureAwait(false);
                var (_, label) = EncodingScoreHelper.CalculateWithLabel(word, examples.Count);
                return new NativeExampleSentenceResult(NativeExampleSentenceStatus.Saved, examples, label);
            }, cancellationToken).ConfigureAwait(false);
    }

    private static ExampleSentence ReadExample(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"), VocabularyWordId = r.Str("VocabularyWordId"), LearningResourceId = r.StrOrNull("LearningResourceId"),
        TargetSentence = r.Str("TargetSentence"), NativeSentence = r.StrOrNull("NativeSentence"),
        AudioUri = r.StrOrNull("AudioUri"), IsCore = r.Bool("IsCore"), IsFlagged = r.Bool("IsFlagged"),
        CreatedAt = r.Time("CreatedAt"), UpdatedAt = r.Time("UpdatedAt"), Source = (ExampleSentenceSource)r.Int("Source"),
        Status = (ExampleSentenceStatus)r.Int("Status"), Register = (SpeechRegister)r.Int("Register"),
        DifficultyLevel = r.IntOrNull("DifficultyLevel"), UserProfileId = r.StrOrNull("UserProfileId"),
    };

    /// <summary>The owner's sentences on the word as the editor shows them: core first, then oldest first.</summary>
    private static Task<List<NativeVocabularyExample>> ExampleRowsAsync(SqliteConnection connection,
        SqliteTransaction? transaction, string owner, string wordId, CancellationToken cancellationToken) =>
        connection.QueryAsync(transaction,
            """
            SELECT * FROM "ExampleSentence" WHERE "UserProfileId" = @owner AND "VocabularyWordId" = @word
            ORDER BY "IsCore" DESC, "CreatedAt", "Id"
            """, r =>
            {
                var example = ReadExample(r);
                return new NativeVocabularyExample(example.Id, example.TargetSentence, example.NativeSentence,
                    example.IsCore, example.IsFlagged, example.Source, example.Register, example.DifficultyLevel);
            }, cancellationToken, ("@owner", owner), ("@word", wordId));

    private static async Task<string> InsertExampleAsync(SqliteConnection connection, SqliteTransaction transaction,
        string owner, string wordId, NativeExampleSentenceDraft clean, ExampleSentenceSource source,
        ExampleSentenceStatus status, bool isCore, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid().ToString();
        var now = DateTime.UtcNow;
        await connection.ExecuteAsync(transaction,
            """
            INSERT INTO "ExampleSentence" ("Id", "VocabularyWordId", "LearningResourceId", "TargetSentence", "NativeSentence",
                "AudioUri", "IsCore", "CreatedAt", "UpdatedAt", "Source", "Status", "Register", "DifficultyLevel",
                "IsFlagged", "UserProfileId")
            VALUES (@id, @word, NULL, @target, @native, NULL, @core, @now, @now, @source, @status, @register,
                @difficulty, 0, @owner)
            """, cancellationToken, ("@id", id), ("@word", wordId), ("@target", clean.TargetSentence),
            ("@native", clean.NativeSentence), ("@core", isCore), ("@now", now), ("@source", source),
            ("@status", status), ("@register", clean.Register), ("@difficulty", clean.DifficultyLevel),
            ("@owner", owner)).ConfigureAwait(false);
        // A new row names every required field; the server sets the owner.
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "ExampleSentence", id,
        [
            ("VocabularyWordId", wordId), ("LearningResourceId", null), ("TargetSentence", clean.TargetSentence),
            ("NativeSentence", clean.NativeSentence), ("AudioUri", null), ("IsCore", isCore), ("CreatedAt", now),
            ("UpdatedAt", now), ("Source", source), ("Status", status), ("Register", clean.Register),
            ("DifficultyLevel", clean.DifficultyLevel), ("IsFlagged", false),
        ], now, cancellationToken).ConfigureAwait(false);
        return id;
    }

    private static async Task UpdateExampleAsync(SqliteConnection connection, SqliteTransaction transaction, string owner,
        string exampleId, CancellationToken cancellationToken, params (string Column, object? Value)[] changes)
    {
        var now = DateTime.UtcNow;
        var set = string.Join(", ", changes.Select((c, i) => $"\"{c.Column}\" = @p{i}"));
        await connection.ExecuteAsync(transaction,
            $"UPDATE \"ExampleSentence\" SET {set}, \"UpdatedAt\" = @now WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
            cancellationToken,
            [.. changes.Select((c, i) => ($"@p{i}", c.Value)), ("@now", now), ("@id", exampleId), ("@owner", owner)])
            .ConfigureAwait(false);
        await DeviceOutbox.EnqueueRowAsync(connection, transaction, owner, "ExampleSentence", exampleId,
            [.. changes, ("UpdatedAt", now)], now, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Trimmed text within the column limits, a known register; null when the sentence is blank or too long.</summary>
    private static NativeExampleSentenceDraft? Cleaned(NativeExampleSentenceDraft? draft)
    {
        if (draft is null || string.IsNullOrWhiteSpace(draft.TargetSentence) || !Enum.IsDefined(draft.Register))
            return null;
        var target = draft.TargetSentence.Trim();
        var native = string.IsNullOrWhiteSpace(draft.NativeSentence) ? null : draft.NativeSentence.Trim();
        if (target.Length > MaxExampleLength || native?.Length > MaxExampleLength)
            return null;
        return new(target, native, draft.Register, draft.DifficultyLevel is >= 1 and <= 5 ? draft.DifficultyLevel : null);
    }

    private static string Clip(string text) => text.Length <= MaxExampleLength ? text : text[..MaxExampleLength];
}
