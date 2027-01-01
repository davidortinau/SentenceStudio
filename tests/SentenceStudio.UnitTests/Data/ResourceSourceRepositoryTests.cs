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
    private readonly ServiceProvider _services;
    private readonly LearningResourceRepository _resources;

    public ResourceSourceRepositoryTests()
    {
        _connection.Open();
        var preferences = new Mock<IPreferencesService>();
        preferences.Setup(p => p.Get("active_profile_id", string.Empty)).Returns(A);
        var services = new ServiceCollection();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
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

    private async Task<string?> StoredAsync(string id) => (await _resources.GetResourceAsync(id))!.SourceKind;

    [Fact]
    public async Task ANewResource_StoresWhatWasChosen_AndNothingElse()
    {
        var plain = await _resources.SaveResourceAsync(new LearningResource { Title = "Plain", MediaType = "Video" });
        var chosen = new LearningResource { Title = "Chosen", SourceKind = "Class", SourceKindChosen = true };
        var unknown = new LearningResource { Title = "Unknown", SourceKind = "hologram", SourceKindChosen = true };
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
        (other.SourceKind, other.SourceKindChosen) = ("reading", true);
        (await _resources.SaveResourceAsync(other)).Should().Be(id);
        other.SourceKindChosen.Should().BeFalse("saved");

        stale.Title = "Film 2";
        (await _resources.SaveResourceAsync(stale)).Should().Be(id);
        (await _resources.GetResourceAsync(id))!.Title.Should().Be("Film 2");
        (await StoredAsync(id)).Should().Be("reading");

        (stale.SourceKind, stale.SourceKindChosen) = (null, true);
        (await _resources.SaveResourceAsync(stale)).Should().Be(id);
        (await StoredAsync(id)).Should().BeNull();
    }
}
