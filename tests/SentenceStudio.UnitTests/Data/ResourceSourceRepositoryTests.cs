using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using Xunit;

namespace SentenceStudio.UnitTests.Data;

/// <summary>Where a resource is from, on the repository the web and Sam save through (they save whole objects).</summary>
public sealed class ResourceSourceRepositoryTests : IDisposable
{
    private const string A = "learner-a";

    private readonly SqliteConnection _connection = new("DataSource=:memory:");
    private readonly Meanwhile _meanwhile = new();
    private readonly ServiceProvider _services;
    private readonly LearningResourceRepository _resources;

    public ResourceSourceRepositoryTests()
    {
        _connection.Open();
        var preferences = new Mock<IPreferencesService>();
        preferences.Setup(p => p.Get("active_profile_id", string.Empty)).Returns(A);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection).AddInterceptors(_meanwhile));
        services.AddScoped<ExampleSentenceRepository>();
        services.AddScoped<VocabularyProgressRepository>();
        services.AddScoped<LearningResourceRepository>();
        services.AddSingleton(preferences.Object);
        _services = services.BuildServiceProvider();
        _resources = new LearningResourceRepository(_services, NullLogger<LearningResourceRepository>.Instance, null!);
        using var scope = _services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        db.Database.EnsureCreated();
        db.UserProfiles.Add(new UserProfile { Id = A, TargetLanguage = "Korean", NativeLanguage = "English" });
        db.SaveChanges();
    }

    public void Dispose()
    {
        _services.Dispose();
        _connection.Dispose();
    }

    [Theory]
    [InlineData(null, "drama")]
    [InlineData("class", "class")]
    public async Task ATranscriptImportedIntoAVideo_KeepsItADrama_UnlessTheLearnerChoseMeanwhile(string? chosen, string expected)
    {
        var id = await _resources.SaveResourceAsync(new LearningResource { Title = "Film", MediaType = "Video" });
        _meanwhile.Chosen = chosen;
        var import = ActivatorUtilities.CreateInstance<EfContentImportCommitter>(_services);

        await import.CommitImportAsync(new ContentImportCommit
        {
            Target = new ImportTarget { Mode = ImportTargetMode.Existing, ExistingResourceId = id, TargetLanguage = "Korean" },
            HarvestTranscript = true, TranscriptText = "안녕하세요", Preview = new ContentImportPreview { SourceText = "안녕하세요" },
        });

        (await _resources.GetResourceAsync(id))!.MediaType.Should().Be("Transcript");
        (await StoredAsync(id)).Should().Be(expected);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnUpdateOfAWordTheResourceHolds_KeepsTheTranscriptAndTheResourcesTime(bool harvest)
    {
        var id = await _resources.SaveResourceAsync(new LearningResource { Title = "Film", MediaType = "Video", Language = "Korean" });
        var old = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        using (var scope = _services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VocabularyWords.Add(new VocabularyWord { Id = "w", UserProfileId = A, TargetLanguageTerm = "사과", NativeLanguageTerm = "pear", Language = "Korean" });
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping { ResourceId = id, VocabularyWordId = "w" });
            await db.SaveChangesAsync();
            await db.LearningResources.ExecuteUpdateAsync(set => set.SetProperty(row => row.UpdatedAt, old));
        }
        var import = ActivatorUtilities.CreateInstance<EfContentImportCommitter>(_services);

        await import.CommitImportAsync(new ContentImportCommit
        {
            Target = new ImportTarget { Mode = ImportTargetMode.Existing, ExistingResourceId = id, TargetLanguage = "Korean" },
            DedupMode = DedupMode.Update, HarvestTranscript = harvest, TranscriptText = harvest ? "사과를 먹어요" : null,
            Preview = new ContentImportPreview
            {
                Rows = [new ImportRow { RowNumber = 1, TargetLanguageTerm = "사과", NativeLanguageTerm = "apple", LexicalUnitType = LexicalUnitType.Word }],
            },
        });

        var stored = (await _resources.GetResourceAsync(id))!;
        stored.UpdatedAt.Should().BeAfter(old);
        (stored.MediaType, stored.Transcript).Should().Be(harvest ? ("Transcript", "사과를 먹어요") : ("Video", null));
        stored.SourceKind.Should().Be(harvest ? "drama" : null);
        stored.Vocabulary.Should().ContainSingle().Which.NativeLanguageTerm.Should().Be("apple");
    }

    /// <summary>Another device's choice, committed between the importer's read of the resource and its first write to it.</summary>
    private sealed class Meanwhile : Microsoft.EntityFrameworkCore.Diagnostics.DbCommandInterceptor
    {
        public string? Chosen { get; set; }

        private void Choose(System.Data.Common.DbCommand command)
        {
            if (Chosen is not { } source || !command.CommandText.Contains("UPDATE \"LearningResource\"", StringComparison.Ordinal))
                return;
            Chosen = null;
            using var write = command.Connection!.CreateCommand();
            write.Transaction = command.Transaction;
            write.CommandText = $"UPDATE \"LearningResource\" SET \"SourceKind\" = '{source}'";
            write.ExecuteNonQuery();
        }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> NonQueryExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            Choose(command);
            return new(result);
        }

        public override ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader>> ReaderExecutingAsync(
            System.Data.Common.DbCommand command, Microsoft.EntityFrameworkCore.Diagnostics.CommandEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<System.Data.Common.DbDataReader> result, CancellationToken cancellationToken = default)
        {
            Choose(command);
            return new(result);
        }
    }

    private async Task<string?> StoredAsync(string id) => (await _resources.GetResourceAsync(id))!.SourceKind;

    [Fact]
    public async Task ANewResource_StoresWhatWasChosen_AndNothingElse()
    {
        var plain = await _resources.SaveResourceAsync(new LearningResource { Title = "Plain", MediaType = "Video" });
        var chosen = new LearningResource { Title = "Chosen", SourceKind = "Class" };
        var unknown = new LearningResource { Title = "Unknown", SourceKind = "hologram" };
        (await _resources.CreateOwnedResourceWithVocabularyAsync(chosen, [], A)).Status.Should().Be(ResourceCreationStatus.Success);
        (await _resources.CreateOwnedResourceWithVocabularyAsync(unknown, [], A)).Status.Should().Be(ResourceCreationStatus.Success);

        (await StoredAsync(plain)).Should().BeNull("its type says it");
        (await StoredAsync(chosen.Id)).Should().Be("class");
        (await StoredAsync(unknown.Id)).Should().BeNull();
    }

    [Fact]
    public async Task ACopyReadBeforeAnotherChoice_DoesNotUndoIt_ButTheLearnersOwnChoiceDoes()
    {
        var id = await _resources.SaveResourceAsync(new LearningResource { Title = "Film", MediaType = "Video" });
        var stale = (await _resources.GetResourceAsync(id))!;
        var other = (await _resources.GetResourceAsync(id))!;
        other.SourceKind = "reading";
        (await _resources.SaveResourceAsync(other)).Should().Be(id);

        stale.Title = "Film 2";
        (await _resources.SaveResourceAsync(stale)).Should().Be(id);
        (await _resources.GetResourceAsync(id))!.Title.Should().Be("Film 2");
        (await StoredAsync(id)).Should().Be("reading");

        stale.SourceKind.Should().Be("reading", "a saved form shows what is stored");
        stale.SourceKind = null;
        (await _resources.SaveResourceAsync(stale)).Should().Be(id);
        (await StoredAsync(id)).Should().BeNull();
    }

    [Fact]
    public async Task APageOpenWhileATranscriptWasHarvested_ChangesOnlyWhatWasEditedInIt()
    {
        var id = await _resources.SaveResourceAsync(new LearningResource { Title = "Film", MediaType = "Video", Language = "Korean" });
        var page = (await _resources.GetResourceAsync(id))!;
        var harvest = (await _resources.GetResourceAsync(id))!;
        (harvest.MediaType, harvest.Transcript, harvest.Tags) = ("Transcript", "안녕", "harvested");
        await _resources.SaveResourceAsync(harvest);

        (page.Title, page.Description) = ("Film 2", "");
        (await _resources.SaveResourceAsync(page)).Should().Be(id);

        var stored = (await _resources.GetResourceAsync(id))!;
        (stored.Title, stored.MediaType, stored.Transcript, stored.Tags).Should().Be(("Film 2", "Transcript", "안녕", "harvested"));
        (page.Transcript, page.MediaType).Should().Be(("안녕", "Transcript"), "the page goes on from what is stored");
        // Saved again with nothing changed, it is not edited again.
        await _resources.SaveResourceAsync(page);
        (await _resources.GetResourceAsync(id))!.UpdatedAt.Should().Be(stored.UpdatedAt);
        // A field the learner empties is emptied.
        page.Transcript = "";
        await _resources.SaveResourceAsync(page);
        (await _resources.GetResourceAsync(id))!.Transcript.Should().BeEmpty();
    }
}
