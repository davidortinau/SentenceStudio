using System.Net.Http.Json;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Api.Auth;
using SentenceStudio.Api.Coach.Persistence;
using SentenceStudio.Api.Feedback.Persistence;
using SentenceStudio.Api.Media;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Api.Tests.Infrastructure;
using SentenceStudio.Api.Tests.Media;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Api.Tests.Coach;

/// <summary>
/// "All your data will be permanently removed" on the real schema, triggers included. Every table of the model gets
/// rows of two learners. Afterwards no column of any table in the database holds the ID of the one who left, and the
/// other learner has all of theirs.
/// </summary>
public sealed class LearnerDataErasurePostgresTests
{
    private const string Shared = "shared-word";

    [Fact]
    public void EveryTableThatNamesALearnerIsErased()
    {
        using var db = new ApplicationDbContext(new DbContextOptionsBuilder<ApplicationDbContext>().UseNpgsql("Host=none").Options);
        var erased = LearnerDataErasure.Tables(db.Model).Select(each => each.Table).ToList();
        foreach (var type in db.Model.GetEntityTypes().Where(type => type.GetProperties().Any(column => column.Name is "UserProfileId" or "UserId" or "OwnerId")))
        {
            // These go with the sign-in account, which the endpoint deletes last.
            if (type.ClrType == typeof(ApplicationUser) || type.ClrType == typeof(RefreshToken) || type.GetTableName()!.StartsWith("AspNet", StringComparison.Ordinal))
                continue;
            // The record of changes for devices has its own way, which the search of the whole database covers.
            if (type.GetTableName()!.StartsWith("Sync", StringComparison.Ordinal))
                continue;
            Assert.Contains(type.GetTableName()!, erased);
        }
        Assert.Equal("VocabularyWord", erased[^1]);
        Assert.Equal(erased.Count, erased.Distinct().Count());
    }

    [ApplicationOperationPostgresFact]
    public async Task NothingOfTheLearnerIsLeftAndNothingOfTheOtherIsGone()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("erasure");
        var (leaving, staying) = (Guid.NewGuid().ToString(), Guid.NewGuid().ToString());
        await SeedAsync(harness, leaving);
        await SeedAsync(harness, staying);
        await SharedWordAsync(harness, leaving, staying);
        await using (var merged = harness.NewContext())
            await merged.Database.ExecuteSqlAsync($"""
                INSERT INTO "SyncWordMerge" ("MergedId", "KeeperId", "OwnerId", "MergedAt") VALUES ('merged-away', {Shared}, {leaving}, now());
                INSERT INTO "SyncFieldTime" ("TableName", "RowId", "ColumnName", "ChangedAt") VALUES ('VocabularyWord', 'merged-away', 'Lemma', now());
                INSERT INTO "SyncFieldTime" ("TableName", "RowId", "ColumnName", "ChangedAt")
                SELECT 'ResourceVocabularyMapping', "Id" || '/merged-away', 'Linked', now() FROM "LearningResource" WHERE "UserProfileId" = {leaving}
                """);
        var before = await CountsAsync(harness, staying);
        Assert.NotEmpty(await FoundAsync(harness, leaving));

        await using (var db = harness.NewContext())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            Assert.True(await LearnerDataErasure.DeleteAsync(db, leaving) > 30);
            // What the deletion asks for to be sure: a second pass finds nothing.
            Assert.Equal(0, await LearnerDataErasure.DeleteAsync(db, leaving));
            await transaction.CommitAsync();
            db.UserProfiles.Remove(await db.UserProfiles.SingleAsync(profile => profile.Id == leaving));
            await db.SaveChangesAsync();
            await LearnerDataErasure.ForgetSyncAsync(db, leaving);
        }

        Assert.Empty(await FoundAsync(harness, leaving));
        Assert.Empty(await FoundAsync(harness, "merged-away"));
        Assert.Equal(before, await CountsAsync(harness, staying));
        await using var check = harness.NewContext();
        Assert.Null((await check.VocabularyWords.SingleAsync(word => word.Id == Shared)).UserProfileId);
        Assert.True(await check.VocabularyProgresses.AnyAsync(progress => progress.VocabularyWordId == Shared && progress.UserId == staying));
    }

    [ApplicationOperationPostgresFact]
    public async Task AnErasureThatIsRolledBackChangesNothing()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("erasure_back");
        var owner = Guid.NewGuid().ToString();
        await SeedAsync(harness, owner);
        var before = await CountsAsync(harness, owner);
        await using (var db = harness.NewContext())
        {
            await using var transaction = await db.Database.BeginTransactionAsync();
            await LearnerDataErasure.DeleteAsync(db, owner);
            await transaction.RollbackAsync();
        }
        Assert.Equal(before, await CountsAsync(harness, owner));
    }

    [ApplicationOperationPostgresFact]
    public async Task DeletingTheAccountTakesEverythingAndADeviceCannotBringItBack()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("erasure_api");
        var owner = Guid.NewGuid().ToString();
        var photos = new InMemoryScenePhotoStore();
        await photos.WriteAsync(owner, $"{Guid.NewGuid():N}.jpg", [1], "image/jpeg", default);
        await photos.WriteAsync(Guid.NewGuid().ToString(), $"{Guid.NewGuid():N}.jpg", [1], "image/jpeg", default);
        using var api = new PostgresApiFactory(harness.ConnectionString).WithWebHostBuilder(builder => builder
            .UseSetting(AccountExistsMiddleware.Setting, "true")
            .ConfigureServices(services => services.AddSingleton<IScenePhotoStore>(photos)));
        var client = api.CreateClient();
        await using (var tables = api.Services.CreateAsyncScope())
        {
            await tables.ServiceProvider.GetRequiredService<CoachDbContext>().Database.MigrateAsync();
            await tables.ServiceProvider.GetRequiredService<FeedbackDbContext>().Database.MigrateAsync();
        }
        await SeedAsync(harness, owner);
        string login;
        using (var scope = api.Services.CreateScope())
        {
            var user = new ApplicationUser { UserName = "leaving@test.local", Email = "leaving@test.local", EmailConfirmed = true, UserProfileId = owner };
            Assert.True((await scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>().CreateAsync(user, "TestPass123!")).Succeeded);
            login = user.Id;
        }
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestJwtGenerator.GenerateToken(userId: login, userProfileId: owner));

        object channel = new { channelUrl = "https://www.youtube.com/@somebody", channelName = "somebody" };
        Assert.NotEqual(System.Net.HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/channels", channel)).StatusCode);

        var answer = await client.DeleteAsync("/api/auth/account");

        Assert.True(answer.IsSuccessStatusCode, await answer.Content.ReadAsStringAsync());
        Assert.Empty(await FoundAsync(harness, owner));
        Assert.Empty(await FoundAsync(harness, login));
        Assert.DoesNotContain(photos.Blobs.Keys, name => name.Contains(Guid.Parse(owner).ToString("N"), StringComparison.Ordinal));
        Assert.Single(photos.Blobs);

        var push = await client.PostAsJsonAsync("/api/sync/v2/push", new { deviceId = "phone", changes = Array.Empty<object>() });
        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, push.StatusCode);
        // The same token is good for hours yet, and nothing else can be saved with it either.
        foreach (var path in new[] { "/api/channels", "/api/v1/coach/sessions", "/api/v1/feedback/preview", "/api/v1/realtime/client-secret" })
            Assert.Equal(System.Net.HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(path, channel)).StatusCode);
        Assert.Empty(await FoundAsync(harness, owner));
    }

    [ApplicationOperationPostgresFact]
    public async Task NothingIsSavedForSomebodyWhoIsGone()
    {
        await using var harness = await ApplicationOperationPostgresHarness.CreateAsync("owner_gone");
        var owner = Guid.NewGuid().ToString();
        await using (var db = harness.NewContext(new OwnerExistsInterceptor()))
        {
            // The profile may come in the same save, as when somebody registers.
            db.UserProfiles.Add(new UserProfile { Id = owner, Name = "n", NativeLanguage = "English", TargetLanguage = "Korean" });
            db.SkillProfiles.Add(new SkillProfile { Id = Guid.NewGuid().ToString(), UserProfileId = owner, Title = "first", Language = "Korean" });
            await db.SaveChangesAsync();
            db.SkillProfiles.Add(new SkillProfile { Id = Guid.NewGuid().ToString(), UserProfileId = owner, Title = "second", Language = "Korean" });
            await db.SaveChangesAsync();
        }
        await using (var page = harness.NewContext(new OwnerExistsInterceptor()))
        {
            // A page that was open, or an import that was running, when the account went.
            await using (var deletion = harness.NewContext())
            {
                await LearnerDataErasure.DeleteAsync(deletion, owner);
                await deletion.UserProfiles.Where(profile => profile.Id == owner).ExecuteDeleteAsync();
            }
            page.LearningResources.Add(new LearningResource { Id = Guid.NewGuid().ToString(), UserProfileId = owner, Title = "late", Language = "Korean" });
            await Assert.ThrowsAsync<OwnerIsGoneException>(() => page.SaveChangesAsync());
            Assert.Throws<OwnerIsGoneException>(() => page.SaveChanges());
        }
        await using var check = harness.NewContext();
        Assert.Empty(await check.LearningResources.ToListAsync());
    }

    // One row in every table, parents first, with whatever a required column takes.
    private static async Task SeedAsync(ApplicationOperationPostgresHarness harness, string owner)
    {
        await using var db = harness.NewContext();
        // The rows only have to be there, not to make sense.
        await db.Database.ExecuteSqlRawAsync("""
            DO $$ DECLARE c record; BEGIN
                FOR c IN SELECT conrelid::regclass AS t, conname FROM pg_constraint WHERE contype = 'c' AND connamespace = 'public'::regnamespace LOOP
                    EXECUTE format('ALTER TABLE %s DROP CONSTRAINT %I', c.t, c.conname);
                END LOOP;
            END $$
            """);
        db.UserProfiles.Add(new UserProfile { Id = owner, Name = "n", NativeLanguage = "English", TargetLanguage = "Korean" });
        await db.SaveChangesAsync();
        var made = new Dictionary<IEntityType, object>();
        foreach (var type in db.Model.GetEntityTypes().Where(type => type.GetTableName() is { } table && !table.StartsWith("AspNet", StringComparison.Ordinal)
            && !table.StartsWith("Sync", StringComparison.Ordinal) && type.ClrType != typeof(RefreshToken) && type.ClrType != typeof(UserProfile) && !type.IsOwned()))
            Make(type);
        db.AddRange(made.Values);
        await db.SaveChangesAsync();

        object Make(IEntityType type)
        {
            if (made.TryGetValue(type, out var there))
                return there;
            var row = Activator.CreateInstance(type.ClrType)!;
            made[type] = row;
            foreach (var column in type.GetProperties().Where(column => !column.IsShadowProperty() && column.PropertyInfo?.CanWrite == true))
            {
                var key = column.GetContainingForeignKeys().FirstOrDefault(each => each.PrincipalEntityType != type);
                object? value = column.Name is "UserProfileId" or "UserId" ? owner
                    : key is not null ? key.PrincipalEntityType.FindPrimaryKey()!.Properties[0].PropertyInfo!.GetValue(Make(key.PrincipalEntityType))
                    : column.IsForeignKey() ? null
                    : column.IsPrimaryKey() && column.ClrType == typeof(string) ? Guid.NewGuid().ToString()
                    : column.ClrType == typeof(string) && !column.IsNullable && string.IsNullOrEmpty((string?)column.PropertyInfo.GetValue(row)) ? Guid.NewGuid().ToString("N")[..Math.Min(32, column.GetMaxLength() ?? 32)]
                    : column.ClrType == typeof(byte[]) && !column.IsNullable ? new byte[] { 1 }
                    : column.ClrType == typeof(DateTime) && column.PropertyInfo.GetValue(row) is DateTime { Ticks: 0 } ? DateTime.UtcNow
                    : Missing.Instance;
                if (value is not Missing)
                    column.PropertyInfo.SetValue(row, value);
            }
            return row;
        }
    }

    private sealed class Missing
    {
        public static readonly Missing Instance = new();
    }

    private static async Task SharedWordAsync(ApplicationOperationPostgresHarness harness, string leaving, string staying)
    {
        await using var db = harness.NewContext();
        db.VocabularyWords.Add(new VocabularyWord { Id = Shared, UserProfileId = leaving, Language = "Korean", TargetLanguageTerm = "물", NativeLanguageTerm = "water" });
        db.VocabularyProgresses.Add(new VocabularyProgress { Id = Guid.NewGuid().ToString(), UserId = staying, VocabularyWordId = Shared });
        await db.SaveChangesAsync();
    }

    private static async Task<List<string>> TextColumnsAsync(ApplicationDbContext db) => await db.Database.SqlQueryRaw<string>("""
        SELECT c.table_name || '|' || c.column_name AS "Value" FROM information_schema.columns c
        JOIN information_schema.tables t ON t.table_name = c.table_name AND t.table_schema = c.table_schema AND t.table_type = 'BASE TABLE'
        WHERE c.table_schema = 'public' AND c.data_type IN ('text', 'character varying', 'uuid', 'json', 'jsonb')
        """).ToListAsync();

    /// <summary>Every column of the database that holds the ID.</summary>
    private static async Task<List<string>> FoundAsync(ApplicationOperationPostgresHarness harness, string id)
    {
        await using var db = harness.NewContext();
        var found = new List<string>();
        foreach (var column in await TextColumnsAsync(db))
        {
            var (table, name) = (column.Split('|')[0], column.Split('|')[1]);
            var sql = $"SELECT count(*)::int AS \"Value\" FROM \"{table}\" WHERE \"{name}\"::text LIKE '%{id}%'";
            if (await db.Database.SqlQueryRaw<int>(sql).SingleAsync() > 0)
                found.Add(column);
        }
        return found;
    }

    private static async Task<SortedDictionary<string, int>> CountsAsync(ApplicationOperationPostgresHarness harness, string owner)
    {
        await using var db = harness.NewContext();
        var counts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        foreach (var (table, column) in LearnerDataErasure.Tables(db.Model))
        {
            var sql = $"SELECT count(*)::int AS \"Value\" FROM \"{table}\" WHERE \"{column}\" = '{owner}'";
            counts[table] = await db.Database.SqlQueryRaw<int>(sql).SingleAsync();
            Assert.True(counts[table] > 0, table + " was not seeded");
        }
        return counts;
    }
}
