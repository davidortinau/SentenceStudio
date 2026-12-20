using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Saved conversations on the native presenter: each message saved as it happens through the
/// owner-scoped store (real SQLite), earlier conversations listed in the chat's language,
/// continued after the app starts again, and deleted; a failed save keeps the transcript and is
/// saved again with the next message.
/// </summary>
public sealed class NativeConversationHistoryTests
{
    [Fact]
    public async Task A_conversation_is_saved_as_it_happens_and_continued_after_the_app_starts_again()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new ScriptedAi();
        string conversationId;
        string scenarioId;

        // Not a using block: the held send below runs while the presenter is alive.
        var first = Presenter(fixture, ai);
        try
        {
            await first.OpenAsync(Launch(fixture));
            var opened = await first.Opening;
            // Opening the page and leaving saves nothing.
            Assert.Equal(0, await CountAsync<Conversation>(fixture));
            var coffee = opened.Scenarios.Single(item => item.DisplayName == "Ordering Coffee");
            scenarioId = coffee.Id;
            await first.SelectScenarioAsync(coffee.Id);
            first.SetDraft("커피 주세요");
            ai.HoldReply = new();
            var sending = first.SendAsync();
            // The learner's message is saved before the reply arrives, with the held opening line.
            await WaitForAsync(() => ai.Continues.Count == 1);
            var early = await ChunksAsync(fixture);
            Assert.Equal(["opening 2", "커피 주세요"], early.Select(chunk => chunk.Text));
            Assert.Equal(0, early[1].Comprehension);
            ai.HoldReply.SetResult();
            var sent = await sending;
            Assert.Empty(sent.Notices);
            await first.ExitAsync();
            var saved = Assert.Single(await RowsAsync<Conversation>(fixture));
            conversationId = saved.Id;
            Assert.Equal((NativeSliceFixture.UserA, "Korean", coffee.Id), (saved.UserProfileId, saved.Language, saved.ScenarioId));
            var chunks = await ChunksAsync(fixture);
            Assert.Equal(["opening 2", "커피 주세요", "reply 1"], chunks.Select(chunk => chunk.Text));
            // The grade added after the reply updated the learner's message.
            Assert.Equal(85, chunks[1].Comprehension);
            Assert.Single(chunks[1].GrammarCorrections);
        }
        finally
        {
            first.Dispose();
        }

        // The app starts again: a new presenter on the same database.
        using var second = Presenter(fixture, ai);
        await second.OpenAsync(Launch(fixture));
        await second.Opening;
        var history = await second.OpenHistoryAsync();
        var item = Assert.Single(history.History!.Items);
        Assert.False(history.History.IsLoading);
        Assert.Equal((conversationId, "Ordering Coffee", 3, "reply 1", false),
            (item.Id, item.Title, item.MessageCount, item.Preview, item.IsCurrent));
        Assert.Equal($"native.conversation.history.item.{conversationId}", item.AccessibilityId);

        var resumed = await second.ResumeAsync(conversationId);
        Assert.Null(resumed.History);
        Assert.Equal(scenarioId, resumed.ActiveScenarioId);
        Assert.Equal(["opening 2", "커피 주세요", "reply 1"], resumed.Messages.Select(message => message.Text));
        Assert.Equal(85, resumed.Messages[1].Comprehension);

        second.SetDraft("감사합니다");
        await second.SendAsync();
        // The AI sees the whole earlier conversation, and the new turn joins the same row.
        Assert.Equal(["opening 2", "커피 주세요", "reply 1", "감사합니다"], ai.Continues[^1].Select(turn => turn.Text));
        Assert.Single(await RowsAsync<Conversation>(fixture));
        Assert.Equal(["opening 2", "커피 주세요", "reply 1", "감사합니다", "reply 2"],
            (await ChunksAsync(fixture)).Select(chunk => chunk.Text));
        Assert.True((await second.OpenHistoryAsync()).History!.Items.Single().IsCurrent);
    }

    [Fact]
    public async Task History_lists_the_chats_language_only_and_never_another_learners()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await fixture.SeedAsync(NativeSliceFixture.UserB, wordCount: 1);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Conversations.AddRange(
                new Conversation { Id = "theirs", UserProfileId = NativeSliceFixture.UserB, Language = "Korean" },
                new Conversation { Id = "spanish", UserProfileId = NativeSliceFixture.UserA, Language = "Spanish" },
                new Conversation { Id = "empty", UserProfileId = NativeSliceFixture.UserA, Language = "Korean" });
            db.ConversationChunks.AddRange(
                new ConversationChunk { Id = "t1", ConversationId = "theirs", UserProfileId = NativeSliceFixture.UserB, Text = "남의 대화", SentTime = DateTime.UtcNow },
                new ConversationChunk { Id = "s1", ConversationId = "spanish", UserProfileId = NativeSliceFixture.UserA, Text = "hola", SentTime = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        using var conversation = Presenter(fixture, new ScriptedAi());
        await conversation.OpenAsync(Launch(fixture));
        await conversation.Opening;

        Assert.Empty((await conversation.OpenHistoryAsync()).History!.Items);
        // Another learner's conversation cannot be continued by its ID.
        var refused = await conversation.ResumeAsync("theirs");
        Assert.Equal(NativeConversationText.ResumeFailed, refused.History!.ErrorKey);
        Assert.Equal(["opening 1"], refused.Messages.Select(message => message.Text));

        await conversation.CloseHistoryAsync();
        await conversation.SelectLanguageAsync("Spanish");
        var spanish = (await conversation.OpenHistoryAsync()).History!.Items;
        Assert.Equal(["spanish"], spanish.Select(item => item.Id));
        Assert.Null(spanish[0].Title);
    }

    [Fact]
    public async Task Deleting_an_earlier_conversation_removes_it_and_deleting_the_open_one_starts_a_new_chat()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new ScriptedAi();
        using var conversation = Presenter(fixture, ai);
        await conversation.OpenAsync(Launch(fixture));
        await conversation.Opening;
        conversation.SetDraft("하나");
        await conversation.SendAsync();
        var scenario = conversation.State.Scenarios[1];
        await conversation.SelectScenarioAsync(scenario.Id);
        conversation.SetDraft("둘");
        await conversation.SendAsync();
        var items = (await conversation.OpenHistoryAsync()).History!.Items;
        Assert.Equal(2, items.Length);
        var open = items.Single(item => item.IsCurrent);
        var earlier = items.Single(item => !item.IsCurrent);

        var afterDelete = await conversation.DeleteHistoryAsync(earlier.Id);
        Assert.Equal([open.Id], afterDelete.History!.Items.Select(item => item.Id));
        Assert.Equal(["opening 2", "둘", "reply 2"], afterDelete.Messages.Select(message => message.Text));
        Assert.Equal([open.Id], (await RowsAsync<Conversation>(fixture)).Select(row => row.Id));
        Assert.DoesNotContain(await ChunksAsync(fixture), chunk => chunk.ConversationId == earlier.Id);

        var starts = ai.Starts;
        var fresh = await conversation.DeleteHistoryAsync(open.Id);
        Assert.Null(fresh.History);
        Assert.Equal(starts + 1, ai.Starts);
        Assert.Equal(["opening 3"], fresh.Messages.Select(message => message.Text));
        Assert.Empty(await RowsAsync<Conversation>(fixture));
    }

    [Fact]
    public async Task A_failed_save_keeps_the_transcript_and_saves_it_with_the_next_message()
    {
        using var fixture = new NativeSliceFixture();
        await fixture.SeedAsync(NativeSliceFixture.UserA, wordCount: 1);
        await SignInAsync(fixture, NativeSliceFixture.EmailA);
        var ai = new ScriptedAi();
        var store = new FlakyStore(fixture.Provider.GetRequiredService<IConversationStore>()) { Failing = true };
        using var conversation = ActivatorUtilities.CreateInstance<NativeConversationPresenter>(fixture.Provider, ai,
            new ScratchShadowingSpeech(), new ScratchShadowingPlayer(), (IServiceScopeFactory)new StoreScopes(fixture.Provider, store));
        await conversation.OpenAsync(Launch(fixture));
        await conversation.Opening;

        conversation.SetDraft("첫 메시지");
        var failed = await conversation.SendAsync();
        Assert.Equal(NativeConversationText.SaveFailed, Assert.Single(failed.Notices).Key);
        Assert.Equal(["opening 1", "첫 메시지", "reply 1"], failed.Messages.Select(message => message.Text));
        Assert.Empty(await RowsAsync<Conversation>(fixture));

        store.Failing = false;
        conversation.SetDraft("두 번째");
        var saved = await conversation.SendAsync();
        Assert.Empty(saved.Notices);
        Assert.Equal(["opening 1", "첫 메시지", "reply 1", "두 번째", "reply 2"],
            (await ChunksAsync(fixture)).Select(chunk => chunk.Text));
        Assert.Equal(85, (await ChunksAsync(fixture))[1].Comprehension);

        // A save that fails at the last message gets one more try on Back.
        store.Failing = true;
        conversation.SetDraft("세 번째");
        await conversation.SendAsync();
        store.Failing = false;
        var exit = await conversation.ExitAsync();
        Assert.Null(exit.ErrorKey);
        Assert.Equal(7, (await ChunksAsync(fixture)).Count);
    }

    private static NativeConversationPresenter Presenter(NativeSliceFixture fixture, INativeConversationAi ai) =>
        ActivatorUtilities.CreateInstance<NativeConversationPresenter>(fixture.Provider, ai,
            new ScratchShadowingSpeech(), new ScratchShadowingPlayer());

    private static NativeActivityLaunch Launch(NativeSliceFixture fixture) =>
        new(NativeActivityCatalog.Conversation, NativeSliceFixture.UserA, new DateOnly(2026, 9, 28), null,
            [fixture.ResourceId(NativeSliceFixture.UserA)], null, [], false, fixture.ResourceId(NativeSliceFixture.UserA),
            PlanActivityType.Conversation);

    private static async Task SignInAsync(NativeSliceFixture fixture, string email) =>
        Assert.Equal(NativePhase.Ready, (await fixture.Auth.SignInAsync(email, "fixture-password")).Phase);

    private static async Task<List<T>> RowsAsync<T>(NativeSliceFixture fixture) where T : class
    {
        using var scope = fixture.Scope();
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Set<T>().AsNoTracking().ToListAsync();
    }

    private static async Task<int> CountAsync<T>(NativeSliceFixture fixture) where T : class =>
        (await RowsAsync<T>(fixture)).Count;

    private static async Task<List<ConversationChunk>> ChunksAsync(NativeSliceFixture fixture) =>
        [.. (await RowsAsync<ConversationChunk>(fixture)).OrderBy(chunk => chunk.SentTime)];

    private static async Task WaitForAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition());
    }

    private sealed class ScriptedAi : INativeConversationAi
    {
        private int _replies;
        public int Starts { get; private set; }
        public List<List<ConversationChunk>> Continues { get; } = [];
        public TaskCompletionSource? HoldReply { get; set; }

        public Task<string?> StartAsync(string owner, ConversationScenario? scenario, string targetLanguage,
            CancellationToken cancellationToken) => Task.FromResult<string?>($"opening {++Starts}");

        public async Task<Reply?> ContinueAsync(string owner, IReadOnlyList<ConversationChunk> chunks,
            ConversationScenario? scenario, string targetLanguage, CancellationToken cancellationToken)
        {
            Continues.Add([.. chunks]);
            if (HoldReply is { } hold)
                await hold.Task;
            HoldReply = null;
            return new Reply
            {
                Message = $"reply {++_replies}",
                Comprehension = 85,
                GrammarCorrections = [new GrammarCorrectionDto { Original = "a", Corrected = "b", Explanation = "c" }],
            };
        }
    }

    /// <summary>The real store, refusing every write while <see cref="Failing"/> (a full disk, a locked database).</summary>
    private sealed class FlakyStore(IConversationStore inner) : IConversationStore
    {
        public bool Failing { get; set; }
        public Task<List<Conversation>> GetAllConversationsAsync() => inner.GetAllConversationsAsync();
        public Task<Conversation?> GetMostRecentConversationAsync() => inner.GetMostRecentConversationAsync();
        public Task<Conversation?> GetConversationAsync(string id) => inner.GetConversationAsync(id);
        public Task<List<ConversationChunk>> GetConversationChunksAsync(string conversationId) => inner.GetConversationChunksAsync(conversationId);
        public Task<string?> SaveConversationAsync(Conversation conversation) =>
            Failing ? Task.FromResult<string?>(null) : inner.SaveConversationAsync(conversation);
        public Task<bool> SaveConversationChunkAsync(ConversationChunk chunk) =>
            Failing ? Task.FromResult(false) : inner.SaveConversationChunkAsync(chunk);
        public Task<bool> DeleteConversationAsync(string conversationId) =>
            Failing ? Task.FromResult(false) : inner.DeleteConversationAsync(conversationId);
        public Task<bool> DeleteConversationChunkAsync(string chunkId) =>
            Failing ? Task.FromResult(false) : inner.DeleteConversationChunkAsync(chunkId);
    }

    /// <summary>The fixture's scopes, answering <see cref="IConversationStore"/> with the flaky one.</summary>
    private sealed class StoreScopes(IServiceProvider root, IConversationStore store) : IServiceScopeFactory
    {
        public IServiceScope CreateScope() => new Scope(root.CreateScope(), store);

        private sealed class Scope(IServiceScope inner, IConversationStore store) : IServiceScope, IServiceProvider
        {
            public IServiceProvider ServiceProvider => this;
            public object? GetService(Type serviceType) =>
                serviceType == typeof(IConversationStore) ? store : inner.ServiceProvider.GetService(serviceType);
            public void Dispose() => inner.Dispose();
        }
    }
}
