using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Data;

/// <summary>
/// The start on the server's database, for the web: one transaction that holds the learner's profile row, so two
/// tabs saving the same draft make its rows once. A word the learner once deleted comes back with its history.
/// </summary>
public sealed class StartRepository(IServiceProvider services, ILogger<StartRepository> logger) : IStartStore
{
    public async Task<StartAccount?> LookAsync(
        string owner, IReadOnlyCollection<string> draftResourceIds, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("The start was asked for without a learner: nothing was read.");
            return null;
        }
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(row => row.Id == owner, cancellationToken);
        var finished = SyncIds.LearnerSetting(owner, LearnerSettings.AllLanguages, LearnerSettings.StartFinished);
        return new StartAccount(profile?.Name, profile?.NativeLanguage, profile?.TargetLanguage,
            await db.VocabularyWords.OwnedBy(owner).CountAsync(cancellationToken),
            !string.IsNullOrWhiteSpace(profile?.TargetCEFRLevel) || await db.LearnerSettings
                .AnyAsync(row => row.UserProfileId == owner && row.Name == LearnerSettings.CurrentLevel, cancellationToken),
            await db.LearnerSettings.AnyAsync(row => row.UserProfileId == owner && row.Id == finished
                && row.Value == LearnerSettings.Yes, cancellationToken),
            await db.LearningResources.AnyAsync(row => row.UserProfileId == owner && draftResourceIds.Contains(row.Id), cancellationToken));
    }

    public async Task SaveAsync(StartSave save, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(save.Owner))
            throw new UnauthorizedAccessException("The start is saved only for the signed-in learner.");
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (HiddenRows.Supported(db))
                await db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "UserProfile" WHERE "Id" = {save.Owner} FOR UPDATE""", cancellationToken);
            await SaveProfileAsync(db, save, cancellationToken);
            if (!await db.SkillProfiles.Where(skill => skill.UserProfileId == save.Owner).InLanguage(save.Language).AnyAsync(cancellationToken))
                db.SkillProfiles.Add(new SkillProfile
                {
                    Id = save.Skill.Id, UserProfileId = save.Owner, Title = save.Skill.Title, Description = save.Skill.Description,
                    Language = save.Skill.Language, CreatedAt = save.Skill.CreatedAt, UpdatedAt = save.Skill.UpdatedAt,
                });
            foreach (var made in save.Resources)
                await SaveResourceAsync(db, save, made, cancellationToken);
            if (save.Finished)
                await LearnerSettingStore.SetAsync(db, save.Owner, LearnerSettings.AllLanguages, LearnerSettings.StartFinished,
                    LearnerSettings.Yes, DateTime.UtcNow, logger, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
        // Study would count without them for five minutes.
        scope.ServiceProvider.GetService<ProgressCacheService>()?.InvalidateAll();
    }

    private async Task SaveProfileAsync(ApplicationDbContext db, StartSave save, CancellationToken cancellationToken)
    {
        if (save.Profile is not { } profile)
            return;
        var stored = await db.UserProfiles.FirstOrDefaultAsync(row => row.Id == save.Owner, cancellationToken);
        if (stored is null)
            db.UserProfiles.Add(stored = new UserProfile { Id = save.Owner, Email = save.Email, CreatedAt = DateTime.UtcNow });
        (stored.NativeLanguage, stored.TargetLanguage) = (profile.NativeLanguage, profile.TargetLanguage);
        if (profile.New is { } made)
            (stored.Name, stored.DisplayLanguage, stored.PreferredSessionMinutes, stored.TargetCEFRLevel) =
                (made.Name, made.DisplayLanguage, made.SessionMinutes, profile.Level);
        await db.SaveChangesAsync(cancellationToken);
        await LearnerSettingStore.AddWhereAbsentAsync(db, save.Owner,
            [(save.Language, LearnerSettings.CurrentLevel, new LanguageLevel(LanguageLevelScales.Cefr, profile.Level).Stored)],
            logger, cancellationToken);
    }

    private static async Task SaveResourceAsync(ApplicationDbContext db, StartSave save, StartResource made, CancellationToken cancellationToken)
    {
        if (await db.LearningResources.AnyAsync(row => row.Id == made.Resource.Id, cancellationToken))
            return;
        var own = await db.VocabularyWords.OwnedBy(save.Owner).InLanguage(save.Language)
            .Select(word => new { word.Id, word.TargetLanguageTerm, word.NativeLanguageTerm }).ToListAsync(cancellationToken);
        var hidden = HiddenRows.Supported(db)
            ? await HiddenRows.HiddenWordsInAsync(db, save.Owner, save.Language, cancellationToken) : [];
        var from = made.Resource;
        db.LearningResources.Add(new LearningResource
        {
            Id = from.Id, UserProfileId = save.Owner, Title = from.Title, Description = from.Description, MediaType = from.MediaType,
            Language = from.Language, Tags = from.Tags, SourceKind = from.SourceKind, CreatedAt = from.CreatedAt, UpdatedAt = from.UpdatedAt,
        });
        var linked = new HashSet<string>(StringComparer.Ordinal);
        foreach (var word in made.Words)
        {
            var id = StartContent.SameWord(word, own.Select(row => (row.Id, row.TargetLanguageTerm, (string?)row.NativeLanguageTerm)));
            if (id is null && StartContent.SameWord(word, hidden) is { } deleted)
            {
                await HiddenRows.ShowWordAgainAsync(db, save.Owner, deleted, DateTime.UtcNow, cancellationToken);
                id = deleted;
            }
            if (id is null)
            {
                id = word.Id;
                db.VocabularyWords.Add(new VocabularyWord
                {
                    Id = word.Id, UserProfileId = save.Owner, TargetLanguageTerm = word.TargetLanguageTerm,
                    NativeLanguageTerm = word.NativeLanguageTerm, Lemma = word.Lemma, PartOfSpeech = word.PartOfSpeech,
                    LexicalUnitType = word.LexicalUnitType, Language = word.Language, Tags = word.Tags,
                    CreatedAt = word.CreatedAt, UpdatedAt = word.UpdatedAt,
                });
            }
            if (linked.Add(id))
                db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                {
                    Id = SyncIds.ResourceLink(from.Id, id), ResourceId = from.Id, VocabularyWordId = id,
                });
        }
        await db.SaveChangesAsync(cancellationToken);
    }
}
