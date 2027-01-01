using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Coach.Operations;
using SentenceStudio.Api.Coach.Operations.Handlers;
using SentenceStudio.Api.Coach.Persistence;
using SentenceStudio.Api.Coach.Tools;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Coach.Operations;

/// <summary>
/// Sam adds a word the learner already has to a resource (issue 715). The receipt "Added" is only
/// true when the word is in the resource afterwards: a link that failed to save is refused, and a
/// word that was already in the resource keeps its receipt.
/// </summary>
public sealed class CoachVocabularyEntryLinkTests : IDisposable
{
    private const string Owner = "user-owner";
    private const string ResourceId = "resource-1";
    private const string WordId = "word-1";

    private readonly SqliteConnection _connection;
    private readonly ServiceProvider _provider;

    public CoachVocabularyEntryLinkTests()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(opt =>
            opt.UseSqlite(_connection)
               .ConfigureWarnings(w => w.Ignore(
                   Microsoft.EntityFrameworkCore.Diagnostics.RelationalEventId.PendingModelChangesWarning)));
        _provider = services.BuildServiceProvider();

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.UserProfiles.Add(new UserProfile { Id = Owner, Name = "Owner", TargetLanguage = "Korean" });
        db.LearningResources.Add(new LearningResource { Id = ResourceId, Title = "Food", UserProfileId = Owner });
        db.VocabularyWords.Add(new VocabularyWord
        {
            Id = WordId,
            UserProfileId = Owner,
            TargetLanguageTerm = "사과",
            NativeLanguageTerm = "apple",
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        });
        db.SaveChanges();
    }

    public void Dispose()
    {
        _provider.Dispose();
        _connection.Dispose();
    }

    private CoachVocabularyEntryHandler NewHandler()
    {
        var ownership = new CoachWriteOwnership(
            _provider.CreateScope().ServiceProvider.GetRequiredService<ApplicationDbContext>());
        var resources = new LearningResourceRepository(
            _provider, NullLogger<LearningResourceRepository>.Instance, new StubFileSystem());
        return new CoachVocabularyEntryHandler(ownership, resources);
    }

    private static string Args() =>
        System.Text.Json.JsonSerializer.Serialize(
            new CoachVocabularyEntryArgs(ResourceId, "사과", "apple", null), CoachNormalizedJson.Options);

    private void Sql(string sql)
    {
        using var command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    private int Links()
    {
        using var scope = _provider.CreateScope();
        return scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .ResourceVocabularyMappings.Count(m => m.ResourceId == ResourceId && m.VocabularyWordId == WordId);
    }

    [Fact]
    public async Task A_word_the_learner_already_has_is_refused_when_the_link_cannot_be_saved()
    {
        // The real repository meets a real database error: the mapping insert is rejected.
        Sql("CREATE TRIGGER refuse_link BEFORE INSERT ON ResourceVocabularyMapping " +
            "BEGIN SELECT RAISE(ABORT, 'link refused'); END;");

        var act = () => NewHandler().ExecuteAsync(Owner, Args(), CancellationToken.None);

        (await act.Should().ThrowAsync<CoachToolException>())
            .Which.Kind.Should().Be(CoachToolFailureKind.DataAccess);
        Links().Should().Be(0);
    }

    [Fact]
    public async Task A_word_already_in_the_resource_keeps_its_added_receipt()
    {
        Sql($"INSERT INTO ResourceVocabularyMapping (Id, ResourceId, VocabularyWordId) VALUES ('m-1', '{ResourceId}', '{WordId}')");

        var execution = await NewHandler().ExecuteAsync(Owner, Args(), CancellationToken.None);

        execution.Summary.Should().Contain("Added");
        Links().Should().Be(1);
    }

    [Fact]
    public async Task A_word_the_learner_already_has_is_linked_and_receipted()
    {
        var execution = await NewHandler().ExecuteAsync(Owner, Args(), CancellationToken.None);

        execution.Summary.Should().Contain("Added");
        Links().Should().Be(1);
    }

    [Fact]
    public async Task Undoing_an_add_of_a_word_already_in_the_resource_keeps_the_learners_own_link()
    {
        Sql($"INSERT INTO ResourceVocabularyMapping (Id, ResourceId, VocabularyWordId) VALUES ('m-1', '{ResourceId}', '{WordId}')");
        var handler = NewHandler();
        var execution = await handler.ExecuteAsync(Owner, Args(), CancellationToken.None);

        var undone = await handler.UndoAsync(Owner, Args(), execution.PriorStateJson!, CancellationToken.None);

        Links().Should().Be(1);
        undone.Summary.Should().NotContain("Removed");
        undone.NothingChanged.Should().BeTrue();
        undone.Summary.Should().Be("Nothing was changed: \u201c\uC0AC\uACFC\u201d was already in Food, so it stays there.");
    }

    [Fact]
    public async Task The_no_change_receipt_is_in_the_learners_display_language()
    {
        Sql($"INSERT INTO ResourceVocabularyMapping (Id, ResourceId, VocabularyWordId) VALUES ('m-1', '{ResourceId}', '{WordId}')");
        Sql($"UPDATE UserProfile SET DisplayLanguage = 'Korean' WHERE Id = '{Owner}'");
        var handler = NewHandler();
        var execution = await handler.ExecuteAsync(Owner, Args(), CancellationToken.None);

        var undone = await handler.UndoAsync(Owner, Args(), execution.PriorStateJson!, CancellationToken.None);

        var korean = System.Globalization.CultureInfo.GetCultureInfo("ko");
        undone.Summary.Should().Be(string.Format(
            korean,
            SentenceStudio.LocalizationManager.Instance.GetString("Coach_VocabularyEntryUndo_NothingChanged", korean),
            "\uC0AC\uACFC",
            "Food"));
        undone.Summary.Should().NotContain("Nothing was changed");
        Links().Should().Be(1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Undoing_an_add_that_made_the_word_removes_the_word_and_does_not_put_it_in_My_Words(bool inASmartList)
    {
        var args = System.Text.Json.JsonSerializer.Serialize(
            new CoachVocabularyEntryArgs(ResourceId, "배", "pear", null), CoachNormalizedJson.Options);
        var handler = NewHandler();
        var execution = await handler.ExecuteAsync(Owner, args, CancellationToken.None);
        if (inASmartList)
        {
            Sql($"INSERT INTO LearningResource (Id, Title, UserProfileId, IsSmartResource, CreatedAt, UpdatedAt) VALUES ('new-words', 'New Words', '{Owner}', 1, '2026-01-01', '2026-01-01')");
            Sql($"INSERT INTO ResourceVocabularyMapping (Id, ResourceId, VocabularyWordId) VALUES ('m-smart', 'new-words', '{execution.EntityId}')");
        }

        await handler.UndoAsync(Owner, args, execution.PriorStateJson!, CancellationToken.None);

        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.VocabularyWords.Select(word => word.Id).Should().Equal(WordId);
        db.ResourceVocabularyMappings.Should().BeEmpty();
        db.LearningResources.Should().NotContain(resource => SentenceStudio.Services.MyWords.Is(resource.Id));
    }

    [Fact]
    public async Task Undoing_an_add_the_learner_moved_since_keeps_the_word()
    {
        var args = System.Text.Json.JsonSerializer.Serialize(
            new CoachVocabularyEntryArgs(ResourceId, "배", "pear", null), CoachNormalizedJson.Options);
        var handler = NewHandler();
        var execution = await handler.ExecuteAsync(Owner, args, CancellationToken.None);
        Sql($"INSERT INTO LearningResource (Id, Title, UserProfileId, IsSmartResource, CreatedAt, UpdatedAt) VALUES ('other', 'Other', '{Owner}', 0, '2026-01-01', '2026-01-01')");
        Sql($"INSERT INTO ResourceVocabularyMapping (Id, ResourceId, VocabularyWordId) VALUES ('m-other', 'other', '{execution.EntityId}')");

        await handler.UndoAsync(Owner, args, execution.PriorStateJson!, CancellationToken.None);

        using var scope = _provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().ResourceVocabularyMappings
            .Where(link => link.VocabularyWordId == execution.EntityId).Select(link => link.ResourceId)
            .Should().Equal("other");
    }

    private async Task<string> MyWordsListAsync()
    {
        // The list exists, with a word of its own in it.
        Sql($"INSERT INTO VocabularyWord (Id, UserProfileId, TargetLanguageTerm, LexicalUnitType, CreatedAt, UpdatedAt) VALUES ('other-word', '{Owner}', '감', 0, '2026-01-01', '2026-01-01')");
        await new LearningResourceRepository(_provider, NullLogger<LearningResourceRepository>.Instance, new StubFileSystem())
            .EnsureWordsHaveResourceAsync(["other-word"], Owner);
        return SentenceStudio.Services.SyncIds.MyWords(Owner, "Korean");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Undoing_an_add_or_a_link_to_My_Words_says_the_word_stays_there_and_why(bool link)
    {
        var list = await MyWordsListAsync();
        ICoachWriteHandler handler;
        string args;
        if (link)
        {
            var linking = new CoachVocabularyLinkHandler(
                new CoachWriteOwnership(_provider.CreateScope().ServiceProvider.GetRequiredService<ApplicationDbContext>()),
                new LearningResourceRepository(_provider, NullLogger<LearningResourceRepository>.Instance, new StubFileSystem()));
            args = System.Text.Json.JsonSerializer.Serialize(new CoachVocabularyLinkArgs(WordId, list), CoachNormalizedJson.Options);
            handler = linking;
        }
        else
        {
            args = System.Text.Json.JsonSerializer.Serialize(new CoachVocabularyEntryArgs(list, "사과", "apple", null), CoachNormalizedJson.Options);
            handler = NewHandler();
        }
        var execution = await handler.ExecuteAsync(Owner, args, CancellationToken.None);

        var undone = await handler.UndoAsync(Owner, args, execution.PriorStateJson!, CancellationToken.None);

        undone.NothingChanged.Should().BeTrue();
        undone.Summary.Should().Be("Nothing was changed: “사과” is in no other resource, so it stays in My Words (Korean).");
    }

    [Fact]
    public async Task Undoing_an_add_to_My_Words_of_a_word_Minimal_Pairs_uses_says_why_it_stays()
    {
        var list = await MyWordsListAsync();
        var args = System.Text.Json.JsonSerializer.Serialize(new CoachVocabularyEntryArgs(list, "배", "pear", null), CoachNormalizedJson.Options);
        var handler = NewHandler();
        var execution = await handler.ExecuteAsync(Owner, args, CancellationToken.None);
        using (var scope = _provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.MinimalPairs.Add(new MinimalPair { Id = "pair", UserId = Owner, VocabularyWordAId = WordId, VocabularyWordBId = execution.EntityId! });
            db.MinimalPairSessions.Add(new MinimalPairSession { Id = "session", UserId = Owner });
            db.MinimalPairAttempts.Add(new MinimalPairAttempt { Id = "answer", UserId = Owner, SessionId = "session", PairId = "pair",
                PromptWordId = execution.EntityId!, SelectedWordId = execution.EntityId! });
            db.SaveChanges();
        }

        var undone = await handler.UndoAsync(Owner, args, execution.PriorStateJson!, CancellationToken.None);

        undone.NothingChanged.Should().BeTrue();
        undone.Lines.Should().Equal(SentenceStudio.LocalizationManager.Instance.GetString(
            "NativeVocabulary_DeleteUsedByAnswers", System.Globalization.CultureInfo.GetCultureInfo("en")));
    }

    [Fact]
    public async Task A_word_Sam_could_neither_link_nor_remove_goes_into_the_list_of_its_resources_language()
    {
        Sql($"UPDATE LearningResource SET Language = 'German' WHERE Id = '{ResourceId}'");
        Sql($"CREATE TRIGGER refuse_link BEFORE INSERT ON ResourceVocabularyMapping WHEN NEW.ResourceId = '{ResourceId}' BEGIN SELECT RAISE(ABORT, 'link refused'); END;");
        Sql("CREATE TRIGGER refuse_delete BEFORE DELETE ON VocabularyWord BEGIN SELECT RAISE(ABORT, 'delete refused'); END;");
        var args = System.Text.Json.JsonSerializer.Serialize(new CoachVocabularyEntryArgs(ResourceId, "Brot", "bread", null), CoachNormalizedJson.Options);

        await ((Func<Task>)(() => NewHandler().ExecuteAsync(Owner, args, CancellationToken.None))).Should().ThrowAsync<CoachToolException>();

        using var scope = _provider.CreateScope();
        scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().ResourceVocabularyMappings.Select(m => m.ResourceId)
            .Should().Equal(SentenceStudio.Services.SyncIds.MyWords(Owner, "German"));
    }

    [Fact]
    public async Task Sam_does_not_delete_My_Words_while_a_word_is_in_no_other_resource_and_says_why()
    {
        var resources = new LearningResourceRepository(
            _provider, NullLogger<LearningResourceRepository>.Instance, new StubFileSystem());
        (await resources.EnsureWordsHaveResourceAsync([WordId], Owner)).Should().BeTrue();
        var handler = new CoachResourceRemovalHandler(resources, new CoachWriteOwnership(
            _provider.CreateScope().ServiceProvider.GetRequiredService<ApplicationDbContext>()));
        var args = System.Text.Json.JsonSerializer.Serialize(
            new CoachResourceRemovalArgs(SentenceStudio.Services.SyncIds.MyWords(Owner, "Korean")), CoachNormalizedJson.Options);

        var act = () => handler.PrepareAsync(Owner, args, CancellationToken.None);

        var refusal = (await act.Should().ThrowAsync<CoachToolException>()).Which;
        refusal.Kind.Should().Be(CoachToolFailureKind.InvalidArgument);
        refusal.Reason.Should().StartWith("My Words (Korean) holds words that are in no other resource");
    }

    [Fact]
    public async Task Undoing_an_add_that_made_the_link_still_removes_it()
    {
        var handler = NewHandler();
        var execution = await handler.ExecuteAsync(Owner, Args(), CancellationToken.None);
        Links().Should().Be(1);

        var undone = await handler.UndoAsync(Owner, Args(), execution.PriorStateJson!, CancellationToken.None);

        Links().Should().Be(0);
        undone.Summary.Should().Contain("Removed");
    }

    [Fact]
    public async Task An_undo_record_from_before_the_link_was_tracked_still_removes_the_link()
    {
        Sql($"INSERT INTO ResourceVocabularyMapping (Id, ResourceId, VocabularyWordId) VALUES ('m-1', '{ResourceId}', '{WordId}')");
        var oldRecord = CoachNormalizedJson.Serialize(new { WordId, ResourceId, CreatedWord = false });

        await NewHandler().UndoAsync(Owner, Args(), oldRecord, CancellationToken.None);

        Links().Should().Be(0);
    }
}
