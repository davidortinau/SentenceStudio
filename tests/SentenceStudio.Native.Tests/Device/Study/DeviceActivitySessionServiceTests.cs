using Microsoft.Data.Sqlite;
using SentenceStudio.DeviceData;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Study;

public sealed class DeviceActivitySessionServiceTests : IDisposable
{
    private const string A = StudyDeviceHarness.OwnerA;
    private const string B = StudyDeviceHarness.OwnerB;
    private const string Type = "VocabularyReview";
    private readonly StudyDeviceHarness _h = new();

    public void Dispose() => _h.Dispose();

    private sealed record Row(string Id, string UserId, string ActivityType, string Key, string State, string Status,
        DateTime Started, DateTime Updated, DateTime? Completed);

    private static Row ReadRow(SqliteDataReader r) => new(r.Str("Id"), r.Str("UserId"), r.Str("ActivityType"),
        r.Str("LaunchContextKey"), r.Str("StateJson"), r.Str("Status"), r.Time("StartedAt"), r.Time("UpdatedAt"),
        r.TimeOrNull("CompletedAt"));

    private Task<List<Row>> RowsAsync(StudyDeviceHarness h, string owner) =>
        h.QueryAsync(owner, "SELECT * FROM \"ActivitySession\" ORDER BY \"Id\"", ReadRow);

    private Task<List<(string Table, string Id, string Data)>> OutboxAsync(string owner) =>
        _h.QueryAsync(owner, "SELECT \"TableName\", \"RowId\", \"Data\" FROM \"_sync_outbox\" ORDER BY \"Seq\"",
            r => (r.Str("TableName"), r.Str("RowId"), r.Str("Data")));

    [Fact]
    public async Task SaveSnapshot_InsertsThenUpdatesTheSameRun_AndResumes()
    {
        var first = await _h.Sessions.SaveSnapshotAsync(A, Type, "ctx", "{\"n\":1}");
        Assert.NotNull(first);
        Assert.Equal(SyncIds.ActivitySession(A, Type, "ctx"), first.Id);
        Assert.Equal(ActivitySessionStatus.InProgress, first.Status);

        var second = await _h.Sessions.SaveSnapshotAsync(A, Type, "ctx", "{\"n\":2}");
        Assert.Equal(first.Id, second!.Id);
        Assert.Equal(first.StartedAt, second.StartedAt);

        var resumable = await _h.Sessions.GetResumableAsync(A, Type, "ctx");
        Assert.Equal("{\"n\":2}", resumable!.StateJson);
        Assert.Null(await _h.Sessions.GetResumableAsync(A, Type, "other"));
        Assert.Null(await _h.Sessions.GetResumableAsync(A, "Other", "ctx"));
        Assert.Single(await RowsAsync(_h, A));

        var queued = await OutboxAsync(A);
        Assert.Equal(2, queued.Count);
        Assert.All(queued, q => Assert.Equal(("ActivitySession", first.Id), (q.Table, q.Id)));
        Assert.Contains("\"Status\":\"InProgress\"", queued[0].Data);
        Assert.Contains("\"StateJson\":\"{\\u0022n\\u0022:2}\"", queued[1].Data.Replace("\\\"", "\\u0022"));
    }

    [Fact]
    public async Task Complete_AndAbandon_ChangeTheRun_AndQueueIt()
    {
        var run = await _h.Sessions.SaveSnapshotAsync(A, Type, "ctx", "{}");
        await _h.Sessions.CompleteAsync(A, Type, "ctx");
        Assert.Null(await _h.Sessions.GetResumableAsync(A, Type, "ctx"));
        var done = Assert.Single(await RowsAsync(_h, A));
        Assert.Equal("Completed", done.Status);
        Assert.NotNull(done.Completed);

        // Completing again finds nothing and changes nothing.
        await _h.Sessions.CompleteAsync(A, Type, "ctx");
        Assert.Equal(2, (await OutboxAsync(A)).Count);

        var again = await _h.Sessions.SaveSnapshotAsync(A, Type, "ctx2", "{}");
        await _h.Sessions.AbandonAsync(A, again!.Id);
        Assert.Null(await _h.Sessions.GetResumableAsync(A, Type, "ctx2"));
        Assert.Equal("Abandoned", (await RowsAsync(_h, A)).Single(r => r.Id == again.Id).Status);
        await _h.Sessions.AbandonAsync(A, "missing");
        Assert.Equal(run!.Id, done.Id);
        Assert.Equal(4, (await OutboxAsync(A)).Count);
    }

    [Fact]
    public async Task SavingAFinishedRun_RevivesTheRowAndKeepsItsRecord()
    {
        var run = await _h.Sessions.SaveSnapshotAsync(A, Type, "ctx", "{\"old\":true}");
        await _h.Sessions.CompleteAsync(A, Type, "ctx");
        var revived = await _h.Sessions.SaveSnapshotAsync(A, Type, "ctx", "{\"new\":true}");

        Assert.Equal(run!.Id, revived!.Id);
        Assert.Equal(ActivitySessionStatus.InProgress, revived.Status);
        Assert.Null(revived.CompletedAt);
        var rows = await RowsAsync(_h, A);
        Assert.Equal(2, rows.Count);
        var record = rows.Single(r => r.Id != run.Id);
        Assert.StartsWith(run.Id + "@", record.Id);
        Assert.Equal("Completed", record.Status);
        Assert.Equal("{\"old\":true}", record.State);
        Assert.Equal("{\"new\":true}", rows.Single(r => r.Id == run.Id).State);
        // Every changed row is queued: insert, complete, the record's insert, the revival.
        Assert.Equal(4, (await OutboxAsync(A)).Count);
    }

    [Fact]
    public async Task ShapeMatchesTheEfService_ForTheSameCalls()
    {
        using var efSide = new StudyDeviceHarness();
        await efSide.Databases.ForOwnerAsync(A, default);
        await _h.Databases.ForOwnerAsync(A, default);
        var ef = efSide.EfSessions(A);

        foreach (IActivitySessionService service in new IActivitySessionService[] { ef, _h.Sessions })
        {
            await service.SaveSnapshotAsync(A, Type, "ctx", "{\"a\":1}");
            await service.SaveSnapshotAsync(A, Type, "ctx", "{\"a\":2}");
            await service.CompleteAsync(A, Type, "ctx");
            await service.SaveSnapshotAsync(A, Type, "ctx", "{\"a\":3}");
            var other = await service.SaveSnapshotAsync(A, Type, "ctx2", "{}");
            await service.AbandonAsync(A, other!.Id);
            await service.SaveSnapshotAsync(A, Type, "ctx2", "{\"b\":1}");
        }

        static string Shape(Row r) =>
            $"{(r.Id.Contains('@') ? "record@" : r.Id)}|{r.UserId}|{r.ActivityType}|{r.Key}|{r.State}|{r.Status}|{r.Completed is not null}";
        var expected = (await RowsAsync(efSide, A)).Select(Shape).Order().ToArray();
        var actual = (await RowsAsync(_h, A)).Select(Shape).Order().ToArray();
        Assert.Equal(expected, actual);
        // Both clients keep the finished runs' records beside the revived rows.
        Assert.Equal(4, actual.Length);
    }

    [Fact]
    public async Task ReceiptRows_AreDeviceOnly_AndNeverQueued()
    {
        const string receipt = ActivitySessionTypes.NativeAttemptReceipt;
        var row = await _h.Sessions.SaveSnapshotAsync(A, receipt, "[\"ctx\",\"turn\"]", "{}");
        await _h.Sessions.SaveSnapshotAsync(A, receipt, "[\"ctx\",\"turn\"]", "{\"again\":1}");
        await _h.Sessions.CompleteAsync(A, receipt, "[\"ctx\",\"turn\"]");
        await _h.Sessions.SaveSnapshotAsync(A, ActivitySessionTypes.NativeSentenceReceipt, "k", "{}");
        Assert.NotNull(row);
        Assert.Equal(2, (await RowsAsync(_h, A)).Count);
        Assert.Empty(await OutboxAsync(A));

        // A synced run beside them is queued.
        await _h.Sessions.SaveSnapshotAsync(A, Type, "ctx", "{}");
        Assert.Single(await OutboxAsync(A));
    }

    [Fact]
    public async Task Owners_AreIsolated()
    {
        await _h.Sessions.SaveSnapshotAsync(A, Type, "ctx", "{\"owner\":\"a\"}");
        Assert.Null(await _h.Sessions.GetResumableAsync(B, Type, "ctx"));
        await _h.Sessions.CompleteAsync(B, Type, "ctx");
        await _h.Sessions.AbandonAsync(B, SyncIds.ActivitySession(A, Type, "ctx"));
        Assert.Equal("InProgress", Assert.Single(await RowsAsync(_h, A)).Status);

        await _h.Sessions.SaveSnapshotAsync(B, Type, "ctx", "{\"owner\":\"b\"}");
        Assert.Equal("{\"owner\":\"a\"}", (await _h.Sessions.GetResumableAsync(A, Type, "ctx"))!.StateJson);
        Assert.Equal("{\"owner\":\"b\"}", (await _h.Sessions.GetResumableAsync(B, Type, "ctx"))!.StateJson);
        Assert.All(await RowsAsync(_h, B), r => Assert.Equal(B, r.UserId));
        Assert.Single(await OutboxAsync(B));
    }

    [Fact]
    public async Task NoUsableOwner_ReadsAndWritesNothing()
    {
        foreach (var owner in new[] { "", "not-a-profile" })
        {
            Assert.Null(await _h.Sessions.GetResumableAsync(owner, Type, "ctx"));
            Assert.Null(await _h.Sessions.SaveSnapshotAsync(owner, Type, "ctx", "{}"));
            await _h.Sessions.CompleteAsync(owner, Type, "ctx");
            await _h.Sessions.AbandonAsync(owner, "id");
        }
        Assert.Empty(Directory.EnumerateFiles(_h.Databases.Root, "*", SearchOption.AllDirectories));
    }
}
