using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using SentenceStudio.Api.Coach.Operations;
using SentenceStudio.Api.Coach.Persistence;
using SentenceStudio.Api.Coach.Tools;

namespace SentenceStudio.Api.Tests.Coach.Operations;

/// <summary>
/// The reason the ledger refuses with, and what the audit records, when an approval loses the
/// claim on every attempt.
/// </summary>
/// <remarks>
/// <para>
/// The same branch <c>CoachWriteRacePostgresTests</c> reaches against a real server, here over
/// SQLite so that it runs where there is no PostgreSQL. Nothing about it needs two connections:
/// the claim is one conditional update whose predicate carries the version the caller read, and
/// <see cref="CoachClaimSpoiler"/> moves that version just before each claim is sent. The row
/// stays <c>Proposed</c> throughout, which is the case the refusal's words have to be true of.
/// </para>
/// <para>
/// Exactly-once under real contention is a claim about PostgreSQL and stays with the race tests.
/// This pins only what follows a claim that changed no row, and at the ledger: the reason is the
/// detail of the API's problem, and the clients show their own text for a refused approval
/// (<c>Coach_WriteRefused</c>), so no screen is tested here.
/// </para>
/// </remarks>
public sealed class CoachWriteClaimLossTests : IDisposable
{
    private const string Owner = "user-claim-loss-owner";
    private const string Conversation = "conv-claim-loss";

    private readonly CoachPersistenceHarness _harness = new();

    public void Dispose() => _harness.Dispose();

    [Fact]
    public async Task An_approval_that_loses_the_claim_on_every_attempt_is_told_to_try_again_and_audited_as_a_lost_claim()
    {
        await SeedConversationAsync();
        var handler = new CountingSkillHandler();

        string operationId;
        await using (var proposing = _harness.NewContext())
        {
            operationId = (await NewLedger(proposing, handler).ProposeAsync(
                Conversation, "turn-claim-loss", CoachToolNames.ProposeSkillEntry, "{}")).OperationId;
        }

        var spoiler = new CoachClaimSpoiler(_ => MoveVersionAsync(operationId));

        await using (var db = NewContext(spoiler))
        {
            var act = async () => await NewLedger(db, handler).AcceptAsync(Conversation, operationId);
            var refusal = (await act.Should().ThrowAsync<CoachToolException>()).Which;

            refusal.Reason.Should().Be(
                "This change could not be approved just now. Try again.",
                "nothing is carrying the change out, so the reason does not say that something is");
        }

        spoiler.Spoiled.Should().Be(
            2, "the caller claimed twice and lost both; otherwise the refusal came from somewhere else");
        handler.Executions.Should().Be(0, "a caller that never held the claim never reaches the handler");

        await using (var check = _harness.NewContext())
        {
            var stored = await check.CoachWriteOperations.AsNoTracking().SingleAsync(o => o.Id == operationId);
            stored.Status.Should().Be(
                CoachWriteOperationStatus.Proposed, "a lost claim changes nothing about the proposal");

            var codes = await check.CoachWriteAudits.AsNoTracking()
                .Where(a => a.OperationId == operationId && a.FailureCode != null)
                .Select(a => a.FailureCode)
                .ToListAsync();

            codes.Should().Equal(
                new[] { CoachWriteFailureCodes.ClaimLost },
                "one refusal, recorded once, under the code that says no write was attempted");
        }

        // Trying again is what the refusal asks for, so it has to work.
        await using var later = _harness.NewContext();
        var receipt = await NewLedger(later, handler).AcceptAsync(Conversation, operationId);

        receipt.Status.Should().Be(CoachWriteOperationStatus.Executed);
        handler.Executions.Should().Be(1);
    }

    private CoachDbContext NewContext(CoachClaimSpoiler spoiler) =>
        new(new DbContextOptionsBuilder<CoachDbContext>(_harness.DbOptions)
            .AddInterceptors(spoiler)
            .Options);

    private CoachWriteOperationService NewLedger(CoachDbContext db, ICoachWriteHandler handler) =>
        CoachWriteTestScope.NewLedger(
            db, _harness.ContentProtector, new[] { handler }, new FakeUserScope(Owner), _harness.Time);

    /// <summary>Stands in for another writer that moves the version and leaves the row Proposed.</summary>
    private async Task MoveVersionAsync(string operationId)
    {
        await using var other = _harness.NewContext();

        (await other.Database.ExecuteSqlInterpolatedAsync(
                $"""UPDATE "CoachWriteOperation" SET "Version" = "Version" + 1 WHERE "Id" = {operationId}"""))
            .Should().Be(1, "the row has to exist for the interference to mean anything");
    }

    private async Task SeedConversationAsync()
    {
        await using var db = _harness.NewContext();
        var now = _harness.Time.GetUtcNow().UtcDateTime;

        db.CoachConversations.Add(new SentenceStudio.Api.Coach.Persistence.History.CoachConversation
        {
            Id = Conversation,
            UserProfileId = Owner,
            ProtectedTitle = "seeded",
            HistoryStartsAt = now,
            ContentProtectionVersion = _harness.ContentProtector.CurrentVersion,
            CreatedAt = now,
            UpdatedAt = now
        });

        await db.SaveChangesAsync();
    }

    /// <summary>A soft write that changes nothing and counts how often it was asked to.</summary>
    private sealed class CountingSkillHandler : ICoachWriteHandler
    {
        private int _executions;

        public int Executions => Volatile.Read(ref _executions);

        public string ToolName => CoachToolNames.ProposeSkillEntry;

        public CoachToolRiskClass RiskClass => CoachToolRiskClass.WriteSoft;

        public CoachWriteUndoKind UndoKind => CoachWriteUndoKind.None;

        public CoachWriteEntityKind EntityKind => CoachWriteEntityKind.SkillProfile;

        public Task<CoachWritePreview> PrepareAsync(
            string userProfileId, string argumentsJson, CancellationToken cancellationToken) =>
            Task.FromResult(new CoachWritePreview(
                "Add a skill.", new[] { "Seeded for the claim loss test." }, EntityId: null, argumentsJson));

        public Task<CoachWriteExecution> ExecuteAsync(
            string userProfileId, string argumentsJson, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _executions);
            return Task.FromResult(new CoachWriteExecution(
                "Added a skill.", Array.Empty<string>(), EntityId: "skill-claim-loss", PriorStateJson: null));
        }

        public Task<CoachWriteExecution> UndoAsync(
            string userProfileId,
            string argumentsJson,
            string priorStateJson,
            CancellationToken cancellationToken) =>
            throw new CoachToolException(
                CoachToolFailureKind.InvalidArgument, ToolName, "This change cannot be reversed.");
    }
}
