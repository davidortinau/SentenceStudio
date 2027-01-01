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
    // The server's own retries go on for minutes when the database is away. Someone waits at this screen, and can try
    // again themselves: a save that did arrive is found, and not made twice.
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    public async Task<StartAccount?> LookAsync(
        string owner, IReadOnlyCollection<string> draftResourceIds, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("The start was asked for without a learner: nothing was read.");
            return null;
        }
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);
        cancellationToken = patience.Token;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var profile = await db.UserProfiles.AsNoTracking().FirstOrDefaultAsync(row => row.Id == owner, cancellationToken);
        var finished = SyncIds.LearnerSetting(owner, LearnerSettings.AllLanguages, LearnerSettings.StartFinished);
        var traces = (StartTrace)await db.Database
            .SqlQueryRaw<int>(StartTraces.Sql(no: HiddenRows.Supported(db) ? "FALSE" : "0"), Owner(db, owner)).SingleAsync(cancellationToken);
        return new StartAccount(profile?.Name, profile?.NativeLanguage, profile?.TargetLanguage, profile?.CreatedAt,
            await db.VocabularyWords.OwnedBy(owner).CountAsync(cancellationToken),
            traces != StartTrace.None || profile is not null && StartTraces.Edited(profile),
            await db.LearnerSettings.AnyAsync(row => row.UserProfileId == owner && row.Id == finished
                && row.Value == LearnerSettings.Yes, cancellationToken),
            await db.LearningResources.AnyAsync(row => row.UserProfileId == owner && draftResourceIds.Contains(row.Id), cancellationToken), traces);
    }

    public async Task<IReadOnlySet<int>> AddedLevelsAsync(string owner, string language, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(owner))
        {
            logger.LogWarning("The added levels were asked for without a learner: nothing was read.");
            return new HashSet<int>();
        }
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return LevelWords.Added(language, await db.LearningResources.AsNoTracking()
            .Where(row => row.UserProfileId == owner && row.Tags != null && row.Tags.Contains("-level-")).Select(row => row.Tags).ToListAsync(cancellationToken));
    }

    public async Task SaveAsync(StartSave save, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(save.Owner))
            throw new UnauthorizedAccessException("The start is saved only for the signed-in learner.");
        using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        patience.CancelAfter(Patience);
        cancellationToken = patience.Token;
        using var scope = services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            db.ChangeTracker.Clear();
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (HiddenRows.Supported(db))
                await db.Database.ExecuteSqlAsync($"""SELECT 1 FROM "UserProfile" WHERE "Id" = {save.Owner} FOR UPDATE""", cancellationToken);
            await SaveProfileAsync(db, save, cancellationToken);
            if (save.Skill is { } skill && !await db.SkillProfiles.Where(row => row.UserProfileId == save.Owner).InLanguage(save.Language).AnyAsync(cancellationToken))
                db.SkillProfiles.Add(new SkillProfile
                {
                    Id = skill.Id, UserProfileId = save.Owner, Title = skill.Title, Description = skill.Description,
                    Language = skill.Language, CreatedAt = skill.CreatedAt, UpdatedAt = skill.UpdatedAt,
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

    // The query is one text for SQLite and PostgreSQL, so its parameter is named.
    private static System.Data.Common.DbParameter Owner(ApplicationDbContext db, string owner)
    {
        using var command = db.Database.GetDbConnection().CreateCommand();
        var parameter = command.CreateParameter();
        (parameter.ParameterName, parameter.Value) = ("owner", owner);
        return parameter;
    }

    private async Task SaveProfileAsync(ApplicationDbContext db, StartSave save, CancellationToken cancellationToken)
    {
        if (save.Profile is null && save.Languages is null)
            return;
        var stored = await db.UserProfiles.FirstOrDefaultAsync(row => row.Id == save.Owner, cancellationToken);
        if (stored is null)
            // The model's own languages are not the learner's.
            db.UserProfiles.Add(stored = new UserProfile { Id = save.Owner, Email = save.Email, CreatedAt = DateTime.UtcNow, NativeLanguage = "", TargetLanguage = "" });
        if (save.Profile is not { } profile)
        {
            if (string.IsNullOrWhiteSpace(stored.NativeLanguage))
                stored.NativeLanguage = save.Languages!.NativeLanguage;
            if (string.IsNullOrWhiteSpace(stored.TargetLanguage))
                stored.TargetLanguage = save.Languages!.TargetLanguage;
            return;
        }
        (stored.Name, stored.NativeLanguage, stored.TargetLanguage) = (profile.Name, profile.NativeLanguage, profile.TargetLanguage);
        (stored.DisplayLanguage, stored.PreferredSessionMinutes, stored.TargetCEFRLevel) = (profile.DisplayLanguage, profile.SessionMinutes, profile.Level);
        await db.SaveChangesAsync(cancellationToken);
        await LearnerSettingStore.AddWhereAbsentAsync(db, save.Owner,
            [(save.Language, LearnerSettings.CurrentLevel, new LanguageLevel(LanguageLevelScales.Cefr, profile.Level).Stored)],
            logger, cancellationToken);
    }

    private static async Task SaveResourceAsync(ApplicationDbContext db, StartSave save, StartResource made, CancellationToken cancellationToken)
    {
        if (await db.LearningResources.AnyAsync(row => row.Id == made.Resource.Id, cancellationToken))
            return;
        // A level has one list: another tab may have added it since this one was opened.
        if (made.Resource.Tags is { } tags && LevelWords.Added(made.Resource.Language ?? string.Empty, [tags]).Count > 0
            && await db.LearningResources.AnyAsync(row => row.UserProfileId == save.Owner && row.Tags == tags, cancellationToken))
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
        var owned = new OwnWords(own.Select(row => (row.Id, row.TargetLanguageTerm, (string?)row.NativeLanguageTerm)));
        var deletedWords = new OwnWords(hidden.Select(row => (row.Id, row.Term, row.Meaning)));
        foreach (var word in made.Words)
        {
            var id = owned.Find(word);
            if (id is null && deletedWords.Find(word) is { } deleted)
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
