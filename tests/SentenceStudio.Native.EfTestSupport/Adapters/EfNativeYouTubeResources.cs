using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
namespace SentenceStudio.Native.Adapters;

/// <summary>The EF build's profile read and resource write for YouTube import.</summary>
public sealed class EfNativeYouTubeResources(IServiceProvider services) : INativeYouTubeResources
{
    public async Task<string?> GetTargetLanguageAsync(string owner, CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var profile = await scope.ServiceProvider.GetRequiredService<UserProfileRepository>()
            .GetByIdAsync(owner, cancellationToken);
        return profile?.TargetLanguage;
    }

    public async Task<string?> SaveVideoResourceAsync(
        string owner, LearningResource resource, CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        // The owner is passed explicitly: the repository writes only for it (empty refuses).
        return await scope.ServiceProvider.GetRequiredService<LearningResourceRepository>()
            .SaveResourceAsync(resource, owner);
    }
}
