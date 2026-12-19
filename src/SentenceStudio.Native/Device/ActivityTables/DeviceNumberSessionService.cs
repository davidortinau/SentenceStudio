using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using SentenceStudio.DeviceData;
using SentenceStudio.DeviceData.Sync;
using SentenceStudio.Native.Device.History;
using SentenceStudio.Native.Device.Quiz;
using SentenceStudio.Services.Numbers;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Spaced;
using SentenceStudio.Shared.Models.Numbers;

namespace SentenceStudio.Native.Device.ActivityTables;

/// <summary>
/// <see cref="INumberSessionService"/> on the device database, with the rules of
/// <see cref="NumberSessionService"/>: items come from the learner's due buckets, padded with
/// random ones; sessions are in memory; an answer is one <c>history.add</c> of a
/// <c>NumberAttempt</c> through <see cref="DeviceHistoryWriter"/>, which also folds the device's
/// provisional copy of the bucket's mastery until the server's arrives. The contexts and counters
/// are the app's reference content, read from the embedded seed. One instance serves one drill
/// (its sessions and attempts are kept in memory), so it is registered per scope.
/// <para>
/// "I was correct" corrects the device's attempt and mastery rows and, when the original answer
/// has not been sent yet, the queued change. After it has been sent the correction stays on the
/// device only: the server keeps history as it was written (docs/nativeaot-phase2-plan.md, batch D
/// report).
/// </para>
/// </summary>
public sealed class DeviceNumberSessionService(
    DeviceDatabases databases,
    IUserScopeProvider scope,
    DeviceHistoryWriter history,
    INumberItemGenerator generator,
    INumberAnswerGrader grader,
    ILogger<DeviceNumberSessionService> logger) : INumberSessionService
{
    private readonly ActivityTableAccess _access = new(databases, scope, logger);
    private readonly Dictionary<Guid, NumberSession> _activeSessions = [];
    private readonly Dictionary<Guid, List<SessionAttempt>> _sessionAttempts = [];

    private sealed class SessionAttempt(string attemptId, int latencyMs, bool isCorrect, string? errorClass)
    {
        public string AttemptId { get; } = attemptId;
        public int LatencyMs { get; } = latencyMs;
        public bool IsCorrect { get; set; } = isCorrect;
        public string? ErrorClass { get; set; } = errorClass;
    }

    public async Task<NumberSession> StartSessionAsync(string userProfileId, string languageCode,
        NumberSessionRequest request, CancellationToken ct = default)
    {
        var connection = await _access.ReadAsync(userProfileId, nameof(StartSessionAsync), ct).ConfigureAwait(false)
            ?? throw new UnauthorizedAccessException("A Number Drill session starts only for the signed-in learner.");
        List<NumberMasteryProgress> due;
        await using (connection.ConfigureAwait(false))
        {
            due = await connection.QueryAsync(
                $"""
                SELECT * FROM "NumberMasteryProgress"
                WHERE "UserProfileId" = @owner AND "LanguageCode" = @language
                  {(string.IsNullOrEmpty(request.ContextCode) ? "" : "AND \"ContextCode\" = @context")}
                  {(request.DueOnly ? "AND \"DueDate\" <= @now" : "")}
                """, ReadMastery, ct, ("@owner", userProfileId), ("@language", languageCode),
                ("@context", request.ContextCode), ("@now", DateTime.UtcNow)).ConfigureAwait(false);
        }

        var reference = NumberReferenceContent.Load(languageCode);
        var items = new List<NumberItem>();
        foreach (var progress in due.Take(request.ItemCount))
        {
            var context = reference.Contexts.FirstOrDefault(c => c.Code == progress.ContextCode);
            if (context is null)
                continue;
            var counter = progress.CounterId is null
                ? null : reference.Counters.FirstOrDefault(c => c.Counter == progress.CounterId);
            items.Add(generator.GenerateItem(new NumberItemRequest(
                ContextCode: context.Code,
                SubModeCode: request.SubModeCode,
                Bucket: progress.Bucket,
                CounterId: counter?.Counter,
                Difficulty: request.Difficulty ?? 1,
                RandomSeed: Random.Shared.Next())));
        }

        if (items.Count < request.ItemCount)
        {
            var contexts = reference.Contexts.Where(c => c.IsActive
                && (string.IsNullOrEmpty(request.ContextCode) || c.Code == request.ContextCode)).ToList();
            var counters = reference.Counters;
            var buckets = new[] { "1-10", "11-99" };
            var needed = request.ItemCount - items.Count;
            for (var i = 0; i < needed && contexts.Count > 0; i++)
            {
                var context = contexts[Random.Shared.Next(contexts.Count)];
                var bucket = buckets[Random.Shared.Next(buckets.Length)];
                var counter = counters.Count > 0 ? counters[Random.Shared.Next(counters.Count)] : null;
                items.Add(generator.GenerateItem(new NumberItemRequest(
                    ContextCode: context.Code,
                    SubModeCode: request.SubModeCode,
                    Bucket: bucket,
                    CounterId: counter?.Counter,
                    Difficulty: request.Difficulty ?? 1,
                    RandomSeed: Random.Shared.Next())));
            }
        }

        var sessionId = Guid.NewGuid();
        var session = new NumberSession(sessionId, items.AsReadOnly(), request, DateTime.UtcNow);
        _activeSessions[sessionId] = session;
        _sessionAttempts[sessionId] = [];
        logger.LogInformation(
            "NumberDrill session started: subMode={SubMode} context={Context} itemCount={ItemCount} dueOnly={DueOnly}",
            request.SubModeCode, request.ContextCode ?? "Any", items.Count, request.DueOnly);
        return session;
    }

    public async Task<NumberAttemptResult> SubmitAnswerAsync(string userProfileId, Guid sessionId, NumberItem item,
        string userAnswer, int latencyMs, CancellationToken ct = default)
    {
        // An absent owner never writes an unowned attempt or mastery row.
        ArgumentException.ThrowIfNullOrWhiteSpace(userProfileId);
        var gradeResult = grader.Grade(item, userAnswer, latencyMs);
        var attempt = new NumberAttempt
        {
            Id = Guid.NewGuid().ToString(),
            UserProfileId = userProfileId,
            LanguageCode = "ko",
            ContextCode = item.ContextCode,
            SubModeCode = item.SubModeCode,
            CounterId = item.CounterId,
            System = item.System,
            Bucket = item.Bucket,
            PromptValue = item.DisplayPrompt,
            ExpectedAnswer = item.CanonicalAnswer,
            UserAnswer = userAnswer,
            IsCorrect = gradeResult.IsCorrect,
            ErrorClass = gradeResult.ErrorClass,
            LatencyMs = latencyMs,
            AttemptedAt = DateTime.UtcNow,
        };
        var masteryId = NumberSyncIdentity.MasteryId(userProfileId, attempt.LanguageCode, attempt.ContextCode,
            attempt.CounterId, attempt.System, attempt.Bucket);

        var before = await ReadMasteryAsync(userProfileId, masteryId, ct).ConfigureAwait(false)
            ?? NumberMasteryFold.NewProgress(userProfileId, attempt.LanguageCode, attempt.ContextCode,
                attempt.CounterId, attempt.System, attempt.Bucket, DateTime.UtcNow);
        var prior = new NumberSm2State(before.EaseFactor, before.Interval, before.Repetitions, before.DueDate);

        // Writes the attempt once and folds the bucket's provisional mastery in the same transaction.
        await history.AddNumberAttemptAsync(attempt, ct).ConfigureAwait(false);
        var progress = await ReadMasteryAsync(userProfileId, masteryId, ct).ConfigureAwait(false)
            ?? throw new InvalidOperationException("The Number Drill answer left no mastery row.");

        if (_sessionAttempts.TryGetValue(sessionId, out var sessionAttempts))
            sessionAttempts.Add(new SessionAttempt(attempt.Id, latencyMs, gradeResult.IsCorrect,
                SummaryErrorClass(item, gradeResult)));

        var snapshot = new MasteryProgressSnapshot(
            progress.CorrectCount, progress.TotalCount, progress.MedianLatencyMs, progress.DueDate);
        logger.LogInformation(
            "NumberDrill graded: subMode={SubMode} context={Context} bucket={Bucket} correct={Correct} latencyMs={LatencyMs}",
            item.SubModeCode, item.ContextCode, item.Bucket, gradeResult.IsCorrect, latencyMs);
        var receipt = new NumberAttemptReceipt(
            attempt.Id, progress.Id, prior,
            new NumberSm2State(progress.EaseFactor, progress.Interval, progress.Repetitions, progress.DueDate),
            progress.LastReviewed, progress.CorrectCount, progress.TotalCount);
        return new NumberAttemptResult(gradeResult, snapshot, receipt);
    }

    public async Task<NumberOverrideResult> OverrideAttemptAsync(string userProfileId, NumberAttemptReceipt receipt,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(receipt);
        if (string.IsNullOrWhiteSpace(userProfileId))
        {
            logger.LogWarning("NumberDrill override refused: no active owner.");
            return NumberOverrideResult.Refused;
        }
        var database = await _access.WriteAsync(userProfileId, nameof(OverrideAttemptAsync), ct).ConfigureAwait(false);
        if (database is null)
            return NumberOverrideResult.Refused;

        return await database.WriteAsync(async (connection, transaction) =>
        {
            var attempt = await connection.FirstOrDefaultAsync(transaction,
                "SELECT * FROM \"NumberAttempt\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                ReadAttempt, ct, ("@id", receipt.AttemptId), ("@owner", userProfileId)).ConfigureAwait(false);
            if (attempt is null)
            {
                logger.LogWarning("NumberDrill override refused: attempt {AttemptId} not found.", receipt.AttemptId);
                return NumberOverrideResult.Refused;
            }
            var progress = await connection.FirstOrDefaultAsync(transaction,
                "SELECT * FROM \"NumberMasteryProgress\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                ReadMastery, ct, ("@id", receipt.MasteryProgressId), ("@owner", userProfileId)).ConfigureAwait(false);
            if (progress is not null && !MatchesAttempt(progress, attempt))
                progress = null;

            if (attempt.IsCorrect)
            {
                MarkSessionAttemptCorrect(attempt.Id);
                return new NumberOverrideResult(NumberOverrideOutcome.AlreadyCorrect,
                    progress is null ? null : Snapshot(progress));
            }
            if (progress is null)
            {
                logger.LogWarning("NumberDrill override refused: mastery row {ProgressId} not found.",
                    receipt.MasteryProgressId);
                return NumberOverrideResult.Refused;
            }

            // The receipt must describe the wrong grade this attempt applied, and the row must
            // still be exactly as that attempt left it.
            var wrong = Sm2Scheduler.Update(receipt.Prior.EaseFactor, receipt.Prior.Interval,
                receipt.Prior.Repetitions, NumberMasteryFold.Sm2Quality(false, attempt.LatencyMs));
            var receiptConsistent = wrong.EaseFactor == receipt.After.EaseFactor
                && wrong.Interval == receipt.After.Interval
                && wrong.Repetitions == receipt.After.Repetitions;
            var unchanged = progress.EaseFactor == receipt.After.EaseFactor
                && progress.Interval == receipt.After.Interval
                && progress.Repetitions == receipt.After.Repetitions
                && SameInstant(progress.DueDate, receipt.After.DueDate)
                && SameInstant(progress.LastReviewed, receipt.LastReviewed)
                && progress.CorrectCount == receipt.CorrectCount
                && progress.TotalCount == receipt.TotalCount;
            if (!receiptConsistent || !unchanged)
            {
                logger.LogWarning(
                    "NumberDrill override refused: mastery row {ProgressId} changed since the attempt.", progress.Id);
                return NumberOverrideResult.Refused;
            }

            var correct = Sm2Scheduler.Update(receipt.Prior.EaseFactor, receipt.Prior.Interval,
                receipt.Prior.Repetitions, NumberMasteryFold.Sm2Quality(true, attempt.LatencyMs));
            progress.CorrectCount++;
            progress.EaseFactor = correct.EaseFactor;
            progress.Interval = correct.Interval;
            progress.Repetitions = correct.Repetitions;
            progress.DueDate = (progress.LastReviewed ?? DateTime.UtcNow).AddDays(correct.Interval);
            await connection.ExecuteAsync(transaction,
                "UPDATE \"NumberAttempt\" SET \"IsCorrect\" = 1 WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                ct, ("@id", attempt.Id), ("@owner", userProfileId)).ConfigureAwait(false);
            await connection.ExecuteAsync(transaction,
                """
                UPDATE "NumberMasteryProgress" SET "CorrectCount" = @correct, "EaseFactor" = @ease,
                    "Interval" = @interval, "Repetitions" = @repetitions, "DueDate" = @due
                WHERE "Id" = @id AND "UserProfileId" = @owner
                """, ct, ("@correct", progress.CorrectCount), ("@ease", progress.EaseFactor),
                ("@interval", progress.Interval), ("@repetitions", progress.Repetitions), ("@due", progress.DueDate),
                ("@id", progress.Id), ("@owner", userProfileId)).ConfigureAwait(false);
            await DeviceQuizRows.MarkProvisionalAsync(connection, transaction, "NumberMasteryProgress", progress.Id, ct)
                .ConfigureAwait(false);
            // Not sent yet: the queued answer now says correct. Already sent: a correction follows it,
            // and the server recalculates the mastery, so every device ends up with the same.
            if (!await CorrectQueuedAttemptAsync(connection, transaction, attempt.Id, ct).ConfigureAwait(false))
                await DeviceOutbox.EnqueueHistoryCorrectAsync(connection, transaction, userProfileId, "NumberAttempt",
                    attempt.Id, DateTime.UtcNow, ct).ConfigureAwait(false);
            MarkSessionAttemptCorrect(attempt.Id);
            return new NumberOverrideResult(NumberOverrideOutcome.Applied, Snapshot(progress));
        }, ct).ConfigureAwait(false);
    }

    public Task<NumberSessionSummary> EndSessionAsync(Guid sessionId, CancellationToken ct = default)
    {
        if (!_activeSessions.TryGetValue(sessionId, out var session))
            throw new InvalidOperationException($"Session {sessionId} not found");
        var attempts = _sessionAttempts.GetValueOrDefault(sessionId) ?? [];
        var summary = new NumberSessionSummary(
            SessionId: sessionId,
            TotalItems: session.Items.Count,
            CorrectCount: attempts.Count(a => a.IsCorrect),
            MedianLatencyMs: Median(attempts.Select(a => a.LatencyMs)),
            ErrorClassBreakdown: attempts
                .Where(a => !a.IsCorrect && !string.IsNullOrEmpty(a.ErrorClass))
                .GroupBy(a => a.ErrorClass!, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal));
        _activeSessions.Remove(sessionId);
        _sessionAttempts.Remove(sessionId);
        return Task.FromResult(summary);
    }

    /// <summary>
    /// The queued change of an attempt that has not been sent now says it was correct. False when
    /// no such change is queued (the answer was sent).
    /// </summary>
    private static async Task<bool> CorrectQueuedAttemptAsync(SqliteConnection connection, SqliteTransaction transaction,
        string attemptId, CancellationToken ct)
    {
        var queued = await connection.FirstOrDefaultAsync(transaction,
            """
            SELECT "ChangeId", "Data" FROM "_sync_outbox"
            WHERE "Kind" = 'history.add' AND "TableName" = 'NumberAttempt' AND "RowId" = @id
            """, r => (Id: r.Str("ChangeId"), Data: r.Str("Data")), ct, ("@id", attemptId)).ConfigureAwait(false);
        if (queued.Data is null)
            return false;
        if (JsonNode.Parse(queued.Data) is JsonObject { } change && change["fields"] is JsonObject fields)
        {
            fields["IsCorrect"] = JsonValue.Create(true);
            await connection.ExecuteAsync(transaction,
                "UPDATE \"_sync_outbox\" SET \"Data\" = @data WHERE \"ChangeId\" = @id", ct,
                ("@data", change.ToJsonString()), ("@id", queued.Id)).ConfigureAwait(false);
        }
        return true;
    }

    private async Task<NumberMasteryProgress?> ReadMasteryAsync(string owner, string id, CancellationToken ct)
    {
        var connection = await _access.ReadAsync(owner, nameof(ReadMasteryAsync), ct).ConfigureAwait(false);
        if (connection is null)
            return null;
        await using (connection.ConfigureAwait(false))
            return await connection.FirstOrDefaultAsync(
                "SELECT * FROM \"NumberMasteryProgress\" WHERE \"Id\" = @id AND \"UserProfileId\" = @owner",
                ReadMastery, ct, ("@id", id), ("@owner", owner)).ConfigureAwait(false);
    }

    private static bool MatchesAttempt(NumberMasteryProgress progress, NumberAttempt attempt) =>
        progress.LanguageCode == attempt.LanguageCode && progress.ContextCode == attempt.ContextCode
        && progress.CounterId == attempt.CounterId && progress.System == attempt.System
        && progress.Bucket == attempt.Bucket;

    private static MasteryProgressSnapshot Snapshot(NumberMasteryProgress progress) =>
        new(progress.CorrectCount, progress.TotalCount, progress.MedianLatencyMs, progress.DueDate);

    // PostgreSQL keeps microseconds; compare stored instants to the millisecond.
    private static bool SameInstant(DateTime? a, DateTime? b) =>
        a is null || b is null
            ? a is null && b is null
            : Math.Abs((a.Value - b.Value).TotalMilliseconds) < 1;

    private static string? SummaryErrorClass(NumberItem item, GradeResult grade)
    {
        if (grade.IsCorrect)
            return null;
        if (item.SubModeCode == "Disambiguate")
            return "system_confusion";
        return string.IsNullOrEmpty(grade.ErrorClass) ? null : grade.ErrorClass;
    }

    private void MarkSessionAttemptCorrect(string attemptId)
    {
        foreach (var attempts in _sessionAttempts.Values)
        {
            var match = attempts.FirstOrDefault(a => a.AttemptId == attemptId);
            if (match is null)
                continue;
            match.IsCorrect = true;
            match.ErrorClass = null;
            return;
        }
    }

    private static int Median(IEnumerable<int> values)
    {
        var sorted = values.Order().ToArray();
        if (sorted.Length == 0)
            return 0;
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1
            ? sorted[middle]
            : (int)Math.Round((sorted[middle - 1] + (long)sorted[middle]) / 2.0);
    }

    private static NumberMasteryProgress ReadMastery(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"), UserProfileId = r.Str("UserProfileId"), LanguageCode = r.Str("LanguageCode"),
        ContextCode = r.Str("ContextCode"), CounterId = r.StrOrNull("CounterId"),
        System = Enum.Parse<NumberSystem>(r.Str("System")), Bucket = r.Str("Bucket"),
        CorrectCount = r.Int("CorrectCount"), TotalCount = r.Int("TotalCount"),
        MedianLatencyMs = r.Int("MedianLatencyMs"), EaseFactor = r.Double("EaseFactor"),
        Interval = r.Int("Interval"), Repetitions = r.Int("Repetitions"), DueDate = r.Time("DueDate"),
        LastReviewed = r.TimeOrNull("LastReviewed"),
    };

    private static NumberAttempt ReadAttempt(SqliteDataReader r) => new()
    {
        Id = r.Str("Id"), UserProfileId = r.Str("UserProfileId"), LanguageCode = r.Str("LanguageCode"),
        ContextCode = r.Str("ContextCode"), SubModeCode = r.Str("SubModeCode"), CounterId = r.StrOrNull("CounterId"),
        System = Enum.Parse<NumberSystem>(r.Str("System")), Bucket = r.Str("Bucket"),
        PromptValue = r.Str("PromptValue"), ExpectedAnswer = r.Str("ExpectedAnswer"),
        UserAnswer = r.StrOrNull("UserAnswer"), IsCorrect = r.Bool("IsCorrect"), ErrorClass = r.StrOrNull("ErrorClass"),
        LatencyMs = r.Int("LatencyMs"), AttemptedAt = r.Time("AttemptedAt"),
    };
}
