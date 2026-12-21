using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Api.Media;
using SentenceStudio.Api.Tests.Speech;

namespace SentenceStudio.Api.Tests.Media;

/// <summary>
/// The real scene photo store against a disposable Azurite (the speech clip tests' server; see
/// <see cref="AzureBlobSpeechClipStoreAzuriteTests"/> for how to start one with podman). Each test
/// names its own <c>scenephoto-test-*</c> container, which the store makes itself, and deletes it.
/// </summary>
public sealed class AzureBlobScenePhotoStoreAzuriteTests : IAsyncLifetime
{
    private static readonly string OwnerA = Guid.NewGuid().ToString();
    private static readonly string OwnerB = Guid.NewGuid().ToString();
    private BlobContainerClient _container = null!;

    public Task InitializeAsync()
    {
        if (AzuriteServer.SkipReason is null)
            _container = new BlobServiceClient(AzuriteServer.ConnectionString)
                .GetBlobContainerClient($"scenephoto-test-{Guid.NewGuid():N}");
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        if (AzuriteServer.SkipReason is null && _container is not null)
            await _container.DeleteIfExistsAsync();
    }

    private AzureBlobScenePhotoStore Store() => new(_container, NullLogger<AzureBlobScenePhotoStore>.Instance);

    [AzuriteFact]
    public async Task The_first_write_makes_the_container_and_the_photo_round_trips_under_the_learners_prefix()
    {
        (await _container.ExistsAsync()).Value.Should().BeFalse();
        var id = Guid.NewGuid();
        var store = Store();

        await store.WriteAsync(OwnerA, $"{id:N}.png", ScenePhotoEndpointsPostgresTests.Png, "image/png", CancellationToken.None);

        (await _container.ExistsAsync()).Value.Should().BeTrue();
        var name = $"scene-images/{Guid.Parse(OwnerA):N}/{id:N}.png";
        var properties = (await _container.GetBlobClient(name).GetPropertiesAsync()).Value;
        properties.ContentType.Should().Be("image/png");
        properties.Metadata.Should().BeEmpty();
        var read = await store.ReadAsync(OwnerA, $"{id:N}.png", CancellationToken.None);
        read!.Value.Content.Should().Equal(ScenePhotoEndpointsPostgresTests.Png);
        read.Value.ContentType.Should().Be("image/png");
    }

    [AzuriteFact]
    public async Task Another_learner_reads_and_removes_nothing_of_a_learners_photo()
    {
        var id = Guid.NewGuid();
        var store = Store();
        await store.WriteAsync(OwnerA, $"{id:N}.jpg", ScenePhotoEndpointsPostgresTests.Jpeg, "image/jpeg", CancellationToken.None);

        (await store.ReadAsync(OwnerB, $"{id:N}.jpg", CancellationToken.None)).Should().BeNull();
        await store.DeleteAsync(OwnerB, id, CancellationToken.None);

        (await store.ReadAsync(OwnerA, $"{id:N}.jpg", CancellationToken.None)).Should().NotBeNull();
    }

    [AzuriteFact]
    public async Task A_removal_takes_every_format_of_the_photo_and_nothing_else()
    {
        var (id, other) = (Guid.NewGuid(), Guid.NewGuid());
        var store = Store();
        await store.WriteAsync(OwnerA, $"{id:N}.png", ScenePhotoEndpointsPostgresTests.Png, "image/png", CancellationToken.None);
        await store.WriteAsync(OwnerA, $"{id:N}.jpg", ScenePhotoEndpointsPostgresTests.Jpeg, "image/jpeg", CancellationToken.None);
        await store.WriteAsync(OwnerA, $"{other:N}.png", ScenePhotoEndpointsPostgresTests.Png, "image/png", CancellationToken.None);

        await store.DeleteAsync(OwnerA, id, CancellationToken.None);
        await store.DeleteAsync(OwnerA, id, CancellationToken.None);

        var names = new List<string>();
        await foreach (var blob in _container.GetBlobsAsync())
            names.Add(blob.Name);
        names.Should().Equal($"scene-images/{Guid.Parse(OwnerA):N}/{other:N}.png");
    }

    [AzuriteFact]
    public async Task Reads_and_removals_before_any_photo_find_nothing()
    {
        var store = Store();

        (await store.ReadAsync(OwnerA, $"{Guid.NewGuid():N}.png", CancellationToken.None)).Should().BeNull();
        await store.DeleteAsync(OwnerA, Guid.NewGuid(), CancellationToken.None);
        (await _container.ExistsAsync()).Value.Should().BeFalse();
    }

    [AzuriteFact]
    public async Task The_api_registration_builds_the_store_on_the_speech_clips_connection()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:media-container"] = $"{AzuriteServer.ConnectionString};ContainerName={_container.Name}",
            })
            .Build();
        var services = new ServiceCollection().AddLogging();
        services.AddScenePhotoStorage(configuration, new Development());
        await using var provider = services.BuildServiceProvider();
        var store = provider.GetRequiredService<IScenePhotoStore>();
        var id = Guid.NewGuid();

        await store.WriteAsync(OwnerA, $"{id:N}.png", ScenePhotoEndpointsPostgresTests.Png, "image/png", CancellationToken.None);

        (await _container.GetBlobClient($"scene-images/{Guid.Parse(OwnerA):N}/{id:N}.png").ExistsAsync()).Value
            .Should().BeTrue();
        provider.GetRequiredService<ScenePhotoStorageDescription>().Text.Should()
            .StartWith("enabled Mode=ConnectionString").And.NotContain("AccountKey");
    }

    private sealed class Development : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "SentenceStudio.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}

/// <summary>When the API keeps no photo store: tests and a host with no media container.</summary>
public sealed class ScenePhotoStorageRegistrationTests
{
    [Theory]
    [InlineData("Testing", "Endpoint=https://example.invalid;ContainerName=media", "Reason=TestingEnvironment")]
    [InlineData("Development", null, "Reason=NoConnectionString")]
    public void No_store_is_registered(string environment, string? connection, string reason)
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:media-container"] = connection })
            .Build();
        var services = new ServiceCollection().AddLogging();

        services.AddScenePhotoStorage(configuration, new Host(environment));

        using var provider = services.BuildServiceProvider();
        provider.GetService<IScenePhotoStore>().Should().BeNull();
        provider.GetRequiredService<ScenePhotoStorageDescription>().Text.Should().Be($"disabled {reason}");
    }

    private sealed class Host(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "SentenceStudio.Api.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } =
            new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
