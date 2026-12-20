using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native.Features.Import;
using SentenceStudio.Services;
namespace SentenceStudio.Native.Adapters;

/// <summary>
/// Runs the shared <see cref="ContentImportService"/> (the service the web and MAUI Import
/// Content page uses) for one verified owner: its AI prompts go through the owner-bound API
/// gateway, its prompt templates come from this assembly, and its reads and writes use the
/// owner's device database (the service scopes every query to the active profile). The owner
/// must be the published device owner and the profile pointer before each call, or nothing is
/// read or written; reads are checked again after. A commit's rows are written for the owner
/// checked before the write: when the owner changed meanwhile, the commit returns no result
/// to show (fail closed) instead of reporting a committed write as refused.
/// </summary>
public sealed class NativeContentImport(
    IServiceProvider services,
    DeviceUserScopeProvider userScope,
    IPreferencesService preferences,
    NativePendingWrites pendingWrites,
    ILoggerFactory loggers,
    IOwnerBoundNativeAiGateway? ai = null) : INativeContentImport
{
    private readonly ILogger _logger = loggers.CreateLogger<NativeContentImport>();

    public async Task<ContentClassificationResult> ClassifyAsync(
        string owner, string content, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        using var scope = services.CreateScope();
        var result = await Service(scope, owner, cancellationToken)
            .ClassifyContentAsync(content, null, cancellationToken);
        RequireOwner(owner);
        return result;
    }

    public async Task<ContentImportPreview> PreviewAsync(
        string owner, ContentImportRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        RequireOwner(owner);
        using var scope = services.CreateScope();
        var import = Service(scope, owner, cancellationToken);
        var preview = await import.ParseContentAsync(request, cancellationToken);
        RequireOwner(owner);
        await import.EnrichPreviewWithDuplicateInfoAsync(preview, cancellationToken);
        RequireOwner(owner);
        return preview;
    }

    public async Task<NativeImportCommitted> CommitAsync(
        string owner, ContentImportCommit commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        RequireOwner(owner);
        var stamp = userScope.CaptureStamp();
        if (stamp.PublishedOwner != owner)
            throw new UnauthorizedAccessException("Content import requires the published device owner.");
        using var scope = services.CreateScope();
        var result = await Service(scope, owner, cancellationToken)
            .CommitImportAsync(commit, cancellationToken);
        // The rows are committed on this device; record them for sync like every native write.
        try
        {
            pendingWrites.MarkPending(owner);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Content import committed but sync tracking was not confirmed.");
        }
        // The rows are committed for the owner checked before the write. When the owner (or the
        // profile pointer) changed meanwhile, the result is not for display, and not a refusal.
        if (IsActiveOwner(owner))
            return new NativeImportCommitted(result);
        _logger.LogWarning("Content import committed, but the device owner changed: no result to show.");
        return new NativeImportCommitted(null);
    }

    public async Task<IReadOnlyList<NativeImportTargetResource>> ListTargetResourcesAsync(
        string owner, CancellationToken cancellationToken)
    {
        RequireOwner(owner);
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var rows = await db.LearningResources.AsNoTracking()
            .Where(resource => resource.UserProfileId == owner && !resource.IsSmartResource)
            .Select(resource => new { resource.Id, resource.Title, resource.Language })
            .ToListAsync(cancellationToken);
        RequireOwner(owner);
        // Source: .OrderBy(r => r.Title) in memory (the default string comparer).
        return rows
            .OrderBy(row => row.Title, Comparer<string?>.Default)
            .Select(row => new NativeImportTargetResource(row.Id, row.Title ?? string.Empty, row.Language))
            .ToList();
    }

    private ContentImportService Service(
        IServiceScope scope, string owner, CancellationToken cancellationToken) =>
        new(services,
            loggers.CreateLogger<ContentImportService>(),
            new OwnerBoundImportAi(owner, ai, IsActiveOwner, cancellationToken),
            NativeImportPrompts.Instance);

    private void RequireOwner(string owner)
    {
        if (!IsActiveOwner(owner))
        {
            _logger.LogWarning("Content import refused an absent or changed owner.");
            throw new UnauthorizedAccessException("Content import requires the current device owner.");
        }
    }

    private bool IsActiveOwner(string owner) =>
        !string.IsNullOrWhiteSpace(owner)
        && userScope.TryGetUserProfileId(out var active)
        && string.Equals(active, owner, StringComparison.Ordinal)
        && string.Equals(
            preferences.Get(UserProfileRepository.ActiveProfileIdKey, string.Empty),
            owner, StringComparison.Ordinal);
}
