using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>A row was to be saved for a learner whose account is gone.</summary>
public sealed class OwnerIsGoneException() : InvalidOperationException("The account this was to be saved for does not exist any more.");

/// <summary>
/// New rows are saved only for a learner who exists, whoever saves them: a page that is still open in a browser, or
/// an import that was running when the account was deleted. Requests to the API are refused before they get here.
/// </summary>
public sealed class OwnerExistsInterceptor : SaveChangesInterceptor
{
    private static readonly ConcurrentDictionary<IEntityType, string?> OwnerProperties = new();

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (eventData.Context is ApplicationDbContext db && Owners(db) is { Count: > 0 } owners
            && await db.UserProfiles.AsNoTracking().CountAsync(profile => owners.Contains(profile.Id), cancellationToken) != owners.Count)
            throw new OwnerIsGoneException();
        return await base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        if (eventData.Context is ApplicationDbContext db && Owners(db) is { Count: > 0 } owners
            && db.UserProfiles.AsNoTracking().Count(profile => owners.Contains(profile.Id)) != owners.Count)
            throw new OwnerIsGoneException();
        return base.SavingChanges(eventData, result);
    }

    // The owners of what is new, without one whose profile is made in the same save.
    private static List<string> Owners(ApplicationDbContext db)
    {
        var made = db.ChangeTracker.Entries<UserProfile>().Where(entry => entry.State == EntityState.Added).Select(entry => entry.Entity.Id).ToHashSet(StringComparer.Ordinal);
        return [.. db.ChangeTracker.Entries().Where(entry => entry.State == EntityState.Added)
            .Select(entry => OwnerProperties.GetOrAdd(entry.Metadata, Property) is { } owner ? entry.Property(owner).CurrentValue as string : null)
            .OfType<string>().Where(owner => owner.Length > 0 && !made.Contains(owner)).Distinct(StringComparer.Ordinal)];
    }

    private static string? Property(IEntityType type) => LearnerDataErasure.OwnerColumn(type) is null ? null
        : type.FindProperty("UserProfileId") is not null ? "UserProfileId" : "UserId";
}
