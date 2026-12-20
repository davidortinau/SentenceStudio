using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Data;

/// <summary>
/// The web's conversation store on PostgreSQL with the migrations applied, two learners: a
/// conversation saved as it happens (a grade saved again on its message), continued, read back
/// in the history, a message taken back and the conversation deleted, each only by its owner.
/// Skips without a scratch server (<c>APP_OPERATION_PG_TEST_CONNECTION</c>).
/// </summary>
public sealed class ConversationStorePostgresTests
{
    [ApplicationOperationPostgresFact]
    public async Task A_conversation_is_saved_continued_and_deleted_by_its_owner_only()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("conversation_store");
        var scope = new SwitchableScope();
        using var services = Services(harness, scope);
        var store = new ConversationRepository(services, NullLogger<ConversationRepository>.Instance);
        var (a, b) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());

        scope.Owner = b;
        var theirs = new ConversationTranscript("Korean", null);
        (await theirs.SaveAsync(store, Chunk("남의 대화", ConversationRole.User))).Should().BeTrue();

        scope.Owner = a;
        var transcript = new ConversationTranscript("Korean", "cafe");
        transcript.Hold(Chunk("어서 오세요", ConversationRole.Assistant));
        var message = Chunk("커피 주세요", ConversationRole.User);
        (await transcript.SaveAsync(store, message)).Should().BeTrue();
        message.Comprehension = 85;
        var unanswered = Chunk("또", ConversationRole.User);
        (await transcript.SaveAsync(store, message, Chunk("네", ConversationRole.Assistant), unanswered)).Should().BeTrue();
        (await transcript.ForgetAsync(store, unanswered)).Should().BeTrue();

        // Read back as the history and continued, as another visit or device would.
        var history = ConversationHistory.Summaries(await store.GetAllConversationsAsync(), "Korean");
        history.Select(item => item.Id).Should().Equal(transcript.ConversationId);
        var stored = await store.GetConversationAsync(transcript.ConversationId);
        stored!.Chunks.OrderBy(chunk => chunk.SentTime).Select(chunk => chunk.Text).Should().Equal("어서 오세요", "커피 주세요", "네");
        stored.Chunks.Single(chunk => chunk.Id == message.Id).Comprehension.Should().Be(85);
        var resumed = ConversationTranscript.Resume(stored);
        (await resumed.SaveAsync(store, Chunk("감사합니다", ConversationRole.User))).Should().BeTrue();
        (await store.GetConversationChunksAsync(transcript.ConversationId)).Should().HaveCount(4);

        // Nothing of the other learner's is read, taken back or deleted.
        (await store.GetConversationAsync(theirs.ConversationId)).Should().BeNull();
        var theirMessage = (await LoadAsync(harness, b)).Chunks.Single().Id;
        (await store.DeleteConversationChunkAsync(theirMessage)).Should().BeFalse();
        (await store.DeleteConversationAsync(theirs.ConversationId)).Should().BeFalse();

        (await store.DeleteConversationAsync(transcript.ConversationId)).Should().BeTrue();
        (await store.GetAllConversationsAsync()).Should().BeEmpty();
        await using (var db = harness.NewContext())
        {
            (await db.Conversations.Select(c => c.UserProfileId).ToListAsync()).Should().Equal(b);
            (await db.ConversationChunks.Select(c => c.Text).ToListAsync()).Should().Equal("남의 대화");
        }

        scope.Owner = null;
        (await store.GetAllConversationsAsync()).Should().BeEmpty("no owner reads nothing");
        (await new ConversationTranscript("Korean", null).SaveAsync(store, Chunk("x", ConversationRole.User)))
            .Should().BeFalse("no owner writes nothing");
    }

    private static async Task<Conversation> LoadAsync(ApplicationOperationPostgresHarness harness, string owner)
    {
        await using var db = harness.NewContext();
        return await db.Conversations.Include(c => c.Chunks).SingleAsync(c => c.UserProfileId == owner);
    }

    private static ConversationChunk Chunk(string text, ConversationRole role) => new()
    {
        Text = text,
        Role = role,
        Author = role == ConversationRole.User ? "Me" : "AI",
        SentTime = DateTime.UtcNow,
    };

    private static ServiceProvider Services(ApplicationOperationPostgresHarness harness, SwitchableScope scope)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IUserScopeProvider>(scope);
        services.AddDbContext<ApplicationDbContext>(options => options.UseNpgsql(harness.ConnectionString)
            .ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift));
        return services.BuildServiceProvider();
    }

    private sealed class SwitchableScope : IUserScopeProvider
    {
        public string? Owner { get; set; }

        public string UserProfileId => Owner ?? throw new UnauthorizedAccessException();

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = Owner ?? string.Empty;
            return Owner is not null;
        }
    }
}
