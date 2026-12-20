using Microsoft.EntityFrameworkCore;
using SentenceStudio.Native;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// The web (or the API, or Sam) changes a profile field or a link while a device holds an older
/// offline change to it. The web writes PostgreSQL directly, so the server knows when only from the
/// change-time triggers (AddSyncChangeTimeTriggers): the later change stands either way.
/// </summary>
public sealed class WebEditOrderTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    [SimulationFact]
    public async Task A_device_profile_edit_made_before_the_webs_edit_of_that_field_loses()
    {
        var owner = Guid.NewGuid().ToString();
        var folder = NewFolder();
        await server.SeedLearnerAsync(owner, 3);
        using var phone = server.Device("phone", owner, folder);
        try
        {
            await phone.SyncAsync();
            phone.Online = false;
            Assert.True(await phone.Profiles.SavePreferredSessionMinutesAsync(owner, 45));
            Assert.True(await phone.Profiles.SaveLearningModeAsync(owner, Shared.Models.LearningMode.PracticeLed));
            await Task.Delay(5);

            // The web changes the session length afterwards, not the mode.
            await using (var db = server.Harness.NewContext())
            {
                var profile = await db.UserProfiles.SingleAsync(p => p.Id == owner);
                profile.PreferredSessionMinutes = 30;
                await db.SaveChangesAsync();
            }

            phone.Online = true;
            await phone.SyncAsync();
            await phone.SyncAsync();

            await using var check = server.Harness.NewContext();
            var stored = await check.UserProfiles.AsNoTracking().SingleAsync(p => p.Id == owner);
            Assert.Equal(30, stored.PreferredSessionMinutes);
            Assert.Equal(Shared.Models.LearningMode.PracticeLed, stored.LearningMode);
            var held = await phone.QueryAsync(
                "SELECT \"PreferredSessionMinutes\", \"LearningMode\" FROM \"UserProfile\" WHERE \"Id\" = @id",
                r => (Minutes: r.GetInt32(0), Mode: r.GetValue(1).ToString()), ("@id", owner));
            Assert.Equal(30, Assert.Single(held).Minutes);
            Assert.Equal(0, await phone.PendingAsync());
        }
        finally
        {
            Cleanup(folder);
        }
    }

    [SimulationFact]
    public async Task A_device_profile_edit_made_after_the_webs_edit_wins()
    {
        var owner = Guid.NewGuid().ToString();
        var folder = NewFolder();
        await server.SeedLearnerAsync(owner, 3);
        using var phone = server.Device("phone", owner, folder);
        try
        {
            await phone.SyncAsync();
            await using (var db = server.Harness.NewContext())
            {
                var profile = await db.UserProfiles.SingleAsync(p => p.Id == owner);
                profile.PreferredSessionMinutes = 30;
                await db.SaveChangesAsync();
            }
            await Task.Delay(5);
            // The phone has not heard of the web's edit, and changes the field later.
            Assert.True(await phone.Profiles.SavePreferredSessionMinutesAsync(owner, 45));
            await phone.SyncAsync();

            await using var check = server.Harness.NewContext();
            Assert.Equal(45, (await check.UserProfiles.AsNoTracking().SingleAsync(p => p.Id == owner))
                .PreferredSessionMinutes);
        }
        finally
        {
            Cleanup(folder);
        }
    }

    [SimulationFact]
    public async Task A_device_relink_made_before_the_web_unlinked_the_word_stays_unlinked()
    {
        var owner = Guid.NewGuid().ToString();
        var folder = NewFolder();
        var word = (await server.SeedLearnerAsync(owner, 3))[0];
        string resource;
        await using (var db = server.Harness.NewContext())
            resource = await db.ResourceVocabularyMappings.AsNoTracking()
                .Where(m => m.VocabularyWordId == word).Select(m => m.ResourceId).SingleAsync();
        using var phone = server.Device("phone", owner, folder);
        try
        {
            await phone.SyncAsync();
            phone.Online = false;
            var library = phone.Library();
            Assert.Equal(NativeResourceMutationResult.Success,
                await library.RemoveVocabularyAsync(owner, resource, word, default));
            Assert.Equal(NativeResourceMutationResult.Success,
                await library.AttachVocabularyAsync(owner, resource, word, "Korean", default));
            await Task.Delay(5);

            // The web removes the word from the resource afterwards.
            await using (var db = server.Harness.NewContext())
            {
                db.ResourceVocabularyMappings.RemoveRange(await db.ResourceVocabularyMappings
                    .Where(m => m.ResourceId == resource && m.VocabularyWordId == word).ToListAsync());
                await db.SaveChangesAsync();
            }

            phone.Online = true;
            await phone.SyncAsync();
            await phone.SyncAsync();

            await using var check = server.Harness.NewContext();
            Assert.False(await check.ResourceVocabularyMappings.AsNoTracking()
                .AnyAsync(m => m.ResourceId == resource && m.VocabularyWordId == word));
            Assert.Empty(await phone.QueryAsync(
                "SELECT \"Id\" FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r AND \"VocabularyWordId\" = @w",
                r => r.GetString(0), ("@r", resource), ("@w", word)));
            Assert.Equal(0, await phone.PendingAsync());
        }
        finally
        {
            Cleanup(folder);
        }
    }

    private static string NewFolder() =>
        Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"web-order-{Guid.NewGuid():N}");

    private static void Cleanup(string folder)
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }
}
