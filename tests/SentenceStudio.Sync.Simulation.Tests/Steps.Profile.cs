using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Native.Device.Stores;
using SentenceStudio.Services.Plans;
using SentenceStudio.Shared.Models;
using Xunit.Abstractions;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// The batch A steps of the sync simulation (docs/nativeaot-phase2-plan.md): profile field edits
/// (<c>profile.update</c>), a skill saved, edited, archived and deleted (<c>row.upsert</c>,
/// <c>row.delete</c> of SkillProfile) and the learner's settings. <see cref="ProfileSteps.ApplyAsync"/>
/// is the step the main run takes when the batches are merged into it; until then the class below
/// runs the same steps against the same server with devices of its own.
/// </summary>
internal sealed class ProfileSteps(SimulatedDevice device)
{
    private readonly DeviceSkillProfileStore _skills = new(device.Databases, new Scope(device.Owner),
        NullLogger<DeviceSkillProfileStore>.Instance);
    private readonly DeviceUserProfileStore _profiles = device.Profiles;

    /// <summary>The skills this learner saved and has not deleted, by ID, as the model expects them.</summary>
    public Dictionary<string, SkillProfile> Skills { get; } = [];

    public async Task<string> ApplyAsync(Random random, List<SkillProfile> known)
    {
        switch (random.Next(6))
        {
            case 0:
            {
                var minutes = random.Next(10, 90);
                if (!await _profiles.SavePreferredSessionMinutesAsync(device.Owner, minutes))
                    throw new InvalidOperationException("The session length was not saved.");
                return $"sets the session length to {minutes}";
            }
            case 1:
            {
                var mode = random.Next(2) == 0 ? LearningMode.LearnerLed : LearningMode.PracticeLed;
                if (!await _profiles.SaveLearningModeAsync(device.Owner, mode))
                    throw new InvalidOperationException("The learning mode was not saved.");
                return $"sets the learning mode to {mode}";
            }
            case 2:
            {
                var name = $"Name {random.Next(1000)}";
                var saved = await _profiles.SaveEditableProfileForOwnerAsync(
                    device.Owner, name, "English", "Korean", null, null, null);
                if (saved < 0)
                    throw new InvalidOperationException("The profile was not saved.");
                return $"renames the learner to {name}";
            }
            case 3:
            {
                var skill = new SkillProfile { Title = $"Skill {random.Next(1000)}", Language = "Korean" };
                if (string.IsNullOrEmpty(await _skills.SaveAsync(skill)))
                    throw new InvalidOperationException("The skill was not saved.");
                Skills[skill.Id] = skill;
                known.Add(skill);
                return $"adds skill {skill.Title}";
            }
            case 4 when known.Count > 0:
            {
                var skill = known[random.Next(known.Count)];
                var stored = await _skills.GetAsync(skill.Id, includeArchived: true);
                if (stored is null)
                    return $"skill {skill.Id[..8]} is not on this device yet";
                stored.Title = $"Edited {random.Next(1000)}";
                await _skills.SaveAsync(stored);
                return $"edits skill {skill.Id[..8]}";
            }
            case 5 when known.Count > 0:
            {
                var skill = known[random.Next(known.Count)];
                var archived = random.Next(2) == 0;
                await _skills.SetArchivedAsync(skill.Id, archived);
                return $"archives skill {skill.Id[..8]}: {archived}";
            }
            default:
                return "does nothing";
        }
    }

    private sealed class Scope(string owner) : IUserScopeProvider
    {
        public string UserProfileId => owner;

        public bool TryGetUserProfileId(out string userProfileId)
        {
            userProfileId = owner;
            return true;
        }
    }
}

/// <summary>
/// Learner 1 on three devices edits the profile and skills offline and online; when everything has
/// settled every device holds the server's profile, skills and settings.
/// </summary>
public sealed class ProfileSyncSimulationTests(SyncSimulationTests.Server server, ITestOutputHelper output)
    : IClassFixture<SyncSimulationTests.Server>
{
    [SimulationTheory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    public async Task Profile_and_skill_edits_from_three_devices_settle_to_the_servers_rows(int seed)
    {
        var random = new Random(seed);
        var folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"profile-{seed}-{Guid.NewGuid():N}");
        var owner = Guid.NewGuid().ToString();
        var other = Guid.NewGuid().ToString();
        await server.SeedLearnerAsync(owner, 30);
        await server.SeedLearnerAsync(other, 30);
        var devices = new[] { 1, 2, 3 }.Select(i => server.Device($"device{i}", owner, folder)).ToList();
        using var stranger = server.Device("stranger", other, folder);
        var steps = new List<string>();
        try
        {
            foreach (var device in devices.Append(stranger))
                await device.SyncAsync();
            var strangerBefore = await stranger.SnapshotAsync();
            var actors = devices.Select(device => new ProfileSteps(device)).ToList();
            var known = new List<SkillProfile>();

            for (var step = 0; step < 150; step++)
            {
                var index = random.Next(devices.Count);
                var device = devices[index];
                var roll = random.Next(10);
                string what;
                if (roll < 2)
                {
                    device.Online = !device.Online;
                    what = device.Online ? "comes online" : "goes offline";
                }
                else if (roll < 5)
                {
                    var result = await device.SyncAsync();
                    what = result is null ? "sync (offline)" : $"sync: pushed {result.Pushed}, refused {result.Refused}, pulled {result.Pulled}";
                }
                else if (roll == 5)
                {
                    device.Restart();
                    actors[index] = new ProfileSteps(device);
                    what = "restarts";
                }
                else
                {
                    what = await actors[index].ApplyAsync(random, known);
                }
                steps.Add($"{step,3} {device.Name}: {what}");
            }

            foreach (var device in devices)
                device.Online = true;
            for (var round = 0; ; round++)
            {
                var moved = 0;
                foreach (var device in devices)
                {
                    var result = await device.SyncAsync();
                    moved += result!.Pushed + result.Refused + result.Pulled;
                }
                if (moved == 0)
                    break;
                Assert.True(round < 10, "Sync did not settle in 10 rounds.");
            }

            using var reference = server.Device("reference", owner, folder);
            await reference.SyncAsync();
            var expected = await reference.SnapshotAsync();
            foreach (var device in devices)
            {
                var actual = await device.SnapshotAsync();
                foreach (var table in new[] { "UserProfile", "SkillProfile", "LearnerSetting" })
                    Assert.True(expected[table].SequenceEqual(actual[table]),
                        $"{device.Name} {table} differs from the server.\nServer: {string.Join("\n  ", expected[table].Take(5))}"
                        + $"\nDevice: {string.Join("\n  ", actual[table].Take(5))}");
                Assert.Equal(0, await device.PendingAsync());
            }

            // Every skill any device saved is on the server unless its edits were all refused; none
            // is another learner's, and the other learner's device saw none of this.
            await using var db = server.Harness.NewContext();
            var serverSkills = await db.SkillProfiles.AsNoTracking().Where(s => s.UserProfileId == owner).ToListAsync();
            foreach (var skill in known)
                Assert.Contains(serverSkills, s => s.Id == skill.Id);
            Assert.Empty(await db.SkillProfiles.AsNoTracking()
                .Where(s => s.UserProfileId == other && known.Select(k => k.Id).Contains(s.Id)).ToListAsync());
            // A profile edit reaches the server (it is not refused and replaced by the old row).
            var profile = await db.UserProfiles.AsNoTracking().SingleAsync(p => p.Id == owner);
            if (steps.Any(line => line.Contains("renames", StringComparison.Ordinal)))
                Assert.StartsWith("Name ", profile.Name);
            if (steps.Any(line => line.Contains("session length", StringComparison.Ordinal)))
                Assert.NotEqual(20, profile.PreferredSessionMinutes);
            await stranger.SyncAsync();
            Assert.Equal(strangerBefore["SkillProfile"], (await stranger.SnapshotAsync())["SkillProfile"]);
            Assert.Equal(strangerBefore["UserProfile"], (await stranger.SnapshotAsync())["UserProfile"]);
        }
        catch (Exception)
        {
            output.WriteLine($"Seed {seed} failed. Steps:");
            foreach (var line in steps)
                output.WriteLine(line);
            throw;
        }
        finally
        {
            foreach (var device in devices)
                device.Dispose();
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(folder))
                Directory.Delete(folder, recursive: true);
        }
    }
}
