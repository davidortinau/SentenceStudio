using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Api.Coach.Operations;
using SentenceStudio.Api.Coach.Operations.Handlers;
using SentenceStudio.Api.Coach.Persistence;
using SentenceStudio.Api.Coach.Tools;
using SentenceStudio.Api.Tests.Coach.Postgres;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Coach.Operations;

/// <summary>
/// Issue 767 through the ledger: undoing Sam's add of a word that was already in the resource
/// keeps the learner's link, and the card the client reads (now and after a reload) says that
/// nothing was changed instead of still saying "Added".
/// </summary>
public sealed class CoachVocabularyAlreadyLinkedUndoPostgresTests : IAsyncLifetime
{
    private const string Owner = "user-owner";
    private const string Conversation = "conv-1";
    private const string ResourceId = "resource-1";
    private const string WordId = "word-1";

    private CoachPostgresHarness _harness = null!;
    private ServiceProvider _appServices = null!;

    public async Task InitializeAsync()
    {
        if (CoachPostgresServer.SkipReason is not null)
        {
            return;
        }

        _harness = await CoachPostgresHarness.CreateAsync("vocab-undo", withApplicationSchema: true);
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(o => o.UseNpgsql(_harness.ConnectionString));
        services.AddSingleton<IFileSystemService, StubFileSystem>();
        _appServices = services.BuildServiceProvider();

        var now = _harness.Time.GetUtcNow().UtcDateTime;
        await using (var db = _harness.NewContext())
        {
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
    }

    public async Task DisposeAsync()
    {
        _appServices?.Dispose();
        if (_harness is not null)
        {
            await _harness.DisposeAsync();
        }
    }

    private async Task SeedAlreadyLinkedAsync(string displayLanguage)
    {
        await using var app = _harness.NewApplicationContext();
        app.UserProfiles.Add(new UserProfile
        {
            Id = Owner, Name = "Owner", NativeLanguage = displayLanguage, TargetLanguage = "Korean",
            DisplayLanguage = displayLanguage
        });
        app.LearningResources.Add(new LearningResource { Id = ResourceId, Title = "Food", UserProfileId = Owner });
        app.VocabularyWords.Add(new VocabularyWord
        {
            Id = WordId, UserProfileId = Owner, TargetLanguageTerm = "사과", NativeLanguageTerm = "apple",
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow
        });
        app.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
        {
            Id = "m-1", ResourceId = ResourceId, VocabularyWordId = WordId
        });
        await app.SaveChangesAsync();
    }

    private CoachWriteOperationService NewLedger(CoachDbContext db, ApplicationDbContext appDb)
    {
        var resources = new LearningResourceRepository(
            _appServices, NullLogger<LearningResourceRepository>.Instance, new StubFileSystem());
        var handlers = new ICoachWriteHandler[]
        {
            new CoachVocabularyEntryHandler(new CoachWriteOwnership(appDb), resources)
        };

        return CoachWriteTestScope.NewLedger(
            db, _harness.ContentProtector, handlers, new FakeUserScope(Owner), _harness.Time);
    }

    /// <summary>
    /// The receipt is in the language the app shows (docs/settings-by-language.md). "Own" rows
    /// give Korean, the language studied, its own app-language choice over the profile's.
    /// </summary>
    [PostgresTheory]
    [InlineData("English", null, "en")]
    [InlineData("Korean", null, "ko")]
    [InlineData("English", LearnerSettings.DisplayTarget, "ko")]
    [InlineData("Korean", LearnerSettings.DisplayTarget, "ko")]
    public async Task Undo_keeps_the_link_and_the_operations_own_receipt_says_nothing_changed(
        string displayLanguage, string? koreansOwnChoice, string cultureName)
    {
        await SeedAlreadyLinkedAsync(displayLanguage);
        if (koreansOwnChoice is not null)
        {
            await using var settings = _harness.NewApplicationContext();
            (await LearnerSettingStore.SetAsync(
                settings, Owner, "Korean", LearnerSettings.DisplayLanguage, koreansOwnChoice,
                DateTime.UtcNow, NullLogger.Instance)).Should().BeTrue();
        }

        await using var appDb = _harness.NewApplicationContext();
        await using var db = _harness.NewContext();
        var ledger = NewLedger(db, appDb);

        var proposal = await ledger.ProposeAsync(
            Conversation, "turn-1", CoachToolNames.ProposeVocabularyEntry,
            System.Text.Json.JsonSerializer.Serialize(
                new CoachVocabularyEntryArgs(ResourceId, "사과", "apple", null), CoachNormalizedJson.Options));
        await ledger.AcceptAsync(Conversation, proposal.OperationId);

        var reversal = await ledger.UndoAsync(Conversation, proposal.OperationId);

        var culture = System.Globalization.CultureInfo.GetCultureInfo(cultureName);
        var expected = string.Format(
            culture,
            SentenceStudio.LocalizationManager.Instance.GetString("Coach_VocabularyEntryUndo_NothingChanged", culture),
            "사과",
            "Food");
        reversal.Summary.Should().Be(expected);

        // What the card reads, straight after the undo and again after a reload.
        await using var reloadDb = _harness.NewContext();
        await using var reloadApp = _harness.NewApplicationContext();
        foreach (var reader in new[] { ledger, NewLedger(reloadDb, reloadApp) })
        {
            var state = await reader.GetStateAsync(Conversation, proposal.OperationId);
            state!.Status.Should().Be(SentenceStudio.Contracts.Coach.CoachWriteStatus.Undone);
            state.Receipt!.Summary.Should().Be(expected);
            state.Summary.Should().Be(expected);
            state.Receipt.Summary.Should().NotStartWith("Added");
        }

        await using var after = _harness.NewApplicationContext();
        after.ResourceVocabularyMappings
            .Count(m => m.ResourceId == ResourceId && m.VocabularyWordId == WordId)
            .Should().Be(1, "the link was the learner's own");

        // The history of what ran stays: the original and its reversal are both on the ledger.
        await using var history = _harness.NewContext();
        history.CoachWriteOperations.Count(o => o.ConversationId == Conversation).Should().Be(2);
    }
}
