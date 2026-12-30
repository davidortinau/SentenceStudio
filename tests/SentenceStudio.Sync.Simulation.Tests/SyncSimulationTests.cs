using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Api.Sync.V2;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Models.Numbers;
using Xunit.Abstractions;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// The sync simulation (docs/nativeaot-phase2-plan.md, "The simulation test"): learner 1 on three
/// devices and learner 2 on one, each a real device database with the device layer's own stores,
/// syncing with the API's own endpoints on scratch PostgreSQL. A seeded generator takes
/// <see cref="Steps"/> steps (offline, online, sync, restart, a lost push answer, or one learner
/// action); then every device syncs until nothing moves and the end checks run. A failure names
/// its seed and prints the steps; <c>SYNC_SIMULATION_SEED</c> replays one seed, and
/// <c>SYNC_SIMULATION_RANDOM_SEEDS</c> runs that many new seeds (the nightly run).
/// </summary>
public sealed class SyncSimulationTests(SyncSimulationTests.Server server, ITestOutputHelper output)
    : IClassFixture<SyncSimulationTests.Server>
{
    private const int Steps = 500;
    private const int WordsPerLearner = 300;

    public static TheoryData<int> Seeds()
    {
        var data = new TheoryData<int>();
        if (int.TryParse(Environment.GetEnvironmentVariable("SYNC_SIMULATION_SEED"), out var one))
        {
            data.Add(one);
            return data;
        }
        if (int.TryParse(Environment.GetEnvironmentVariable("SYNC_SIMULATION_RANDOM_SEEDS"), out var random))
        {
            for (var i = 0; i < random; i++)
                data.Add(Random.Shared.Next());
            return data;
        }
        for (var seed = 1; seed <= 20; seed++)
            data.Add(seed);
        return data;
    }

    [SimulationTheory]
    [MemberData(nameof(Seeds))]
    public async Task Every_device_ends_with_the_servers_rows_and_nothing_is_lost(int seed)
    {
        var run = new Run(seed, server, output);
        try
        {
            await run.ExecuteAsync();
        }
        catch (Exception)
        {
            output.WriteLine($"Seed {seed} failed. Steps:");
            foreach (var line in run.Log)
                output.WriteLine(line);
            throw;
        }
        finally
        {
            run.Dispose();
        }
    }

    /// <summary>One run: its learners, devices, the expected outcome and the steps taken.</summary>
    private sealed class Run(int seed, Server server, ITestOutputHelper output) : IDisposable
    {
        private readonly Random _random = new(seed);
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"{seed}-{Guid.NewGuid():N}");
        private readonly string _learner1 = Guid.NewGuid().ToString();
        private readonly string _learner2 = Guid.NewGuid().ToString();
        private readonly Dictionary<string, List<string>> _words = [];
        private readonly List<SimulatedDevice> _devices = [];
        private readonly Expected _expected1 = new();
        private readonly Expected _expected2 = new();
        // The batches' steps (phase 2), per learner: profile and skills, remembered words and lookups,
        // diary and minimal pairs, and the library's edits, deletes and merges.
        private readonly Dictionary<SimulatedDevice, (DeviceData.DeviceDatabases Databases, ProfileSteps Steps)> _profileSteps = [];
        private readonly Dictionary<string, List<SkillProfile>> _skills = [];
        private readonly Dictionary<string, ActivitySteps> _activitySteps = [];
        private readonly Dictionary<string, ActivityTableSteps> _tableSteps = [];
        private readonly Dictionary<string, LibrarySteps.Model> _library = [];
        private readonly Dictionary<string, HashSet<string>> _pool = [];
        private readonly Dictionary<string, ConversationSteps> _conversations = [];
        private readonly Dictionary<string, DailyReviewSteps> _dailyReviews = [];

        public List<string> Log { get; } = [];

        public async Task ExecuteAsync()
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            _words[_learner1] = await server.SeedLearnerAsync(_learner1, WordsPerLearner);
            _words[_learner2] = await server.SeedLearnerAsync(_learner2, WordsPerLearner);
            foreach (var learner in new[] { _learner1, _learner2 })
            {
                _pool[learner] = new HashSet<string>(_words[learner], StringComparer.Ordinal);
                _skills[learner] = [];
                _activitySteps[learner] = new ActivitySteps(_random, learner);
                _tableSteps[learner] = new ActivityTableSteps(learner, _words[learner]);
                _library[learner] = new LibrarySteps.Model();
                _conversations[learner] = new ConversationSteps(learner);
                _dailyReviews[learner] = new DailyReviewSteps(learner, _words[learner]);
            }
            for (var i = 1; i <= 3; i++)
                _devices.Add(server.Device($"learner1-device{i}", _learner1, _folder));
            var other = server.Device("learner2-device", _learner2, _folder);
            _devices.Add(other);
            foreach (var device in _devices)
                await device.SyncAsync();

            for (var step = 0; step < Steps; step++)
            {
                // Learner 2 acts now and then, on their own device.
                var device = _random.Next(10) == 0 ? other : _devices[_random.Next(3)];
                await StepAsync(step, device);
            }

            Log.Add("end: every device online, syncing until nothing moves");
            foreach (var device in _devices)
                device.Online = true;
            for (var round = 0; ; round++)
            {
                var moved = 0;
                foreach (var device in _devices)
                {
                    var result = await device.SyncAsync();
                    moved += result!.Pushed + result.Refused + result.Pulled;
                }
                if (moved == 0)
                    break;
                if (round == 10)
                    throw new InvalidOperationException("Sync did not settle in 10 rounds.");
            }

            await CheckAsync();
            output.WriteLine($"Seed {seed}: {Steps} steps, {_expected1.Answers.Values.Sum()} answers, settled and checked in {clock.Elapsed.TotalSeconds:F1} s");
        }

        private async Task StepAsync(int step, SimulatedDevice device)
        {
            var expected = device.Owner == _learner1 ? _expected1 : _expected2;
            var roll = _random.Next(100);
            string what;
            switch (roll)
            {
                case < 8:
                    device.Online = !device.Online;
                    what = device.Online ? "comes online" : "goes offline";
                    break;
                case < 30:
                    var result = await device.SyncAsync();
                    what = result is null ? "sync (offline, skipped)" : $"sync: pushed {result.Pushed}, refused {result.Refused}, pulled {result.Pulled}";
                    break;
                case < 34:
                    device.Restart();
                    what = "restarts";
                    break;
                case < 38:
                    var lost = await device.SyncAsync(loseTheAnswer: true);
                    what = device.Online ? "sync with the push's answer lost" : "sync (offline, skipped)";
                    if (lost is not null)
                        what += $": pushed {lost.Pushed}, pulled {lost.Pulled}";
                    break;
                case < 50:
                {
                    var word = Pick(_words[device.Owner]);
                    var correct = _random.Next(3) != 0;
                    await device.Progress.RecordAttemptAsync(new VocabularyAttempt
                    {
                        VocabularyWordId = word, UserId = device.Owner, Activity = "VocabularyQuiz",
                        InputMode = InputMode.Text.ToString(), WasCorrect = correct, DifficultyWeight = 1f,
                        ContextType = "Isolated", UserInput = word, ExpectedAnswer = word, ResponseTimeMs = 1500,
                    });
                    expected.Answers[word] = expected.Answers.GetValueOrDefault(word) + 1;
                    what = $"answers {word} ({(correct ? "right" : "wrong")})";
                    break;
                }
                case < 54:
                {
                    var word = Pick(_words[device.Owner]);
                    var action = _random.Next(2) == 0 ? VocabularyLearnerAction.MarkKnown : VocabularyLearnerAction.PracticeAgain;
                    var mark = await device.Progress.SetLearnerMarkAsync([word], action, device.Owner);
                    what = $"{action} {word}: {(mark.RefusalKey ?? "changed")}";
                    break;
                }
                case < 59:
                {
                    var id = Guid.NewGuid().ToString();
                    await device.History.AddUserActivityAsync(new UserActivity
                    {
                        Id = id, UserProfileId = device.Owner, Activity = "Cloze", Input = "x",
                        Accuracy = _random.Next(100), Fluency = _random.Next(100),
                    }, default);
                    expected.Activities.Add(id);
                    what = $"activity answer {id[..8]}";
                    break;
                }
                case < 64:
                {
                    var bucket = $"{_random.Next(3) * 10 + 1}-{_random.Next(3) * 10 + 10}";
                    await device.History.AddNumberAttemptAsync(new NumberAttempt
                    {
                        UserProfileId = device.Owner, LanguageCode = "ko", ContextCode = "age", SubModeCode = "read",
                        System = NumberSystem.Native, Bucket = bucket, PromptValue = "3", ExpectedAnswer = "셋",
                        UserAnswer = "셋", IsCorrect = _random.Next(2) == 0, LatencyMs = _random.Next(1000, 20000),
                        AttemptedAt = DateTime.UtcNow,
                    }, default);
                    expected.NumberAnswers[bucket] = expected.NumberAnswers.GetValueOrDefault(bucket) + 1;
                    what = $"number answer in {bucket}";
                    break;
                }
                case < 66:
                {
                    var id = Guid.NewGuid().ToString();
                    await device.History.AddWordAssociationScoreAsync(new WordAssociationScore
                    {
                        Id = id, UserProfileId = device.Owner, RoundScore = _random.Next(6), TotalClues = 5,
                        WordIds = string.Join(',', Enumerable.Range(0, 5).Select(_ => Pick(_words[device.Owner]))),
                    }, default);
                    expected.Rounds.Add(id);
                    what = $"word association round {id[..8]}";
                    break;
                }
                case < 72:
                    what = await ProfileStepsOf(device).ApplyAsync(_random, _skills[device.Owner]);
                    break;
                case < 78:
                    what = await _activitySteps[device.Owner].StepAsync(device);
                    break;
                case < 82:
                    what = await _dailyReviews[device.Owner].StepAsync(device, _random);
                    break;
                case < 87:
                    what = await _tableSteps[device.Owner].StepAsync(device, _random, step);
                    break;
                case < 93:
                    what = await LibrarySteps.StepAsync(device, _library[device.Owner], _random, _pool[device.Owner]);
                    break;
                case < 96:
                    what = await _conversations[device.Owner].StepAsync(device, _random, step, server);
                    break;
                default:
                {
                    var value = (1000 + 500 * _random.Next(19)).ToString(CultureInfo.InvariantCulture);
                    if (!await device.Profiles.SetLanguageSettingAsync(device.Owner, "Korean",
                            LearnerSettings.QuizAdvanceMs, value))
                        throw new InvalidOperationException("The setting was not saved.");
                    var stamp = (await device.QueryAsync(
                        "SELECT \"UpdatedAt\" FROM \"LearnerSetting\" WHERE \"Name\" = @name",
                        r => r.GetString(0), ("@name", LearnerSettings.QuizAdvanceMs))).Single();
                    expected.Settings.Add((stamp, value));
                    what = $"sets the quiz advance to {value} at {stamp}";
                    break;
                }
            }
            Log.Add($"{step,3} {device.Name}: {what}");
        }

        private async Task CheckAsync()
        {
            // 1. Every device of a learner holds exactly the server's rows: what a fresh device
            // copies from the server now.
            foreach (var (owner, name) in new[] { (_learner1, "learner1-reference"), (_learner2, "learner2-reference") })
            {
                using var reference = server.Device(name, owner, _folder);
                await reference.SyncAsync();
                var expectedRows = await reference.SnapshotAsync();
                foreach (var device in _devices.Where(d => d.Owner == owner))
                {
                    var actual = await device.SnapshotAsync();
                    foreach (var (table, rows) in expectedRows)
                    {
                        var held = actual[table];
                        if (!rows.SequenceEqual(held))
                            throw new Xunit.Sdk.XunitException(
                                $"{device.Name} {table} differs from the server.\nOnly on the server:\n  "
                                + string.Join("\n  ", rows.Except(held).Take(5))
                                + "\nOnly on the device:\n  " + string.Join("\n  ", held.Except(rows).Take(5)));
                    }
                }
            }

            await using var db = server.Harness.NewContext();
            foreach (var (owner, expected) in new[] { (_learner1, _expected1), (_learner2, _expected2) })
            {
                // 2. Every answer made on any device is on the server exactly once (the quiz's own words
                // here; the library's words, merged and deleted, are check 5's).
                var pool = _pool[owner].ToList();
                var answers = await db.VocabularyLearningContexts.AsNoTracking()
                    .Join(db.VocabularyProgresses.AsNoTracking().Where(p => p.UserId == owner && pool.Contains(p.VocabularyWordId)),
                        c => c.VocabularyProgressId, p => p.Id, (c, p) => p.VocabularyWordId)
                    .GroupBy(word => word).Select(g => new { Word = g.Key, Count = g.Count() })
                    .ToDictionaryAsync(g => g.Word, g => g.Count);
                Assert.Equal(expected.Answers.OrderBy(a => a.Key), answers.OrderBy(a => a.Key));
                var activities = await db.UserActivities.AsNoTracking().Where(a => a.UserProfileId == owner)
                    .Select(a => a.Id).ToListAsync();
                Assert.Equal(expected.Activities.Order(), activities.Order());
                var rounds = await db.WordAssociationScores.AsNoTracking().Where(a => a.UserProfileId == owner)
                    .Select(a => a.Id).ToListAsync();
                Assert.Equal(expected.Rounds.Order(), rounds.Order());

                // 3. Calculated rows are what the server derives from the history.
                var mastery = await db.NumberMasteryProgresses.AsNoTracking().Where(m => m.UserProfileId == owner)
                    .ToDictionaryAsync(m => m.Bucket, m => m.TotalCount);
                Assert.Equal(expected.NumberAnswers.OrderBy(a => a.Key), mastery.OrderBy(a => a.Key));
                var progress = await db.VocabularyProgresses.AsNoTracking()
                    .Where(p => p.UserId == owner && pool.Contains(p.VocabularyWordId)).ToListAsync();
                // A mark keeps the counts, so each word's attempts are its answers.
                Assert.Equal(expected.Answers.OrderBy(a => a.Key),
                    progress.Where(p => p.TotalAttempts > 0)
                        .Select(p => new KeyValuePair<string, int>(p.VocabularyWordId, p.TotalAttempts))
                        .OrderBy(a => a.Key));

                // 4. The setting holds the latest edit made on any device.
                if (expected.Settings.Count > 0)
                {
                    var latest = expected.Settings.MaxBy(s => s.Stamp, StringComparer.Ordinal);
                    var stored = await db.LearnerSettings.AsNoTracking()
                        .SingleAsync(s => s.UserProfileId == owner && s.Name == LearnerSettings.QuizAdvanceMs);
                    Assert.Equal(latest.Value, stored.Value);
                }

                // 5. A deleted word is hidden on the server with its answers and on no device; every
                // library answer is kept, including one made on a word merged away meanwhile.
                await LibrarySteps.CheckAsync(server, owner, _library[owner], _devices, _pool[owner]);
                // 6. Remembered words, lookups (the earliest first time kept), diary and minimal pairs.
                await _activitySteps[owner].CheckAsync(db);
                await _tableSteps[owner].CheckAsync(server);
                // Conversations from the devices and the web: every one not deleted, with its messages.
                await _conversations[owner].CheckAsync(server);
                await _dailyReviews[owner].CheckAsync(db);
                // Every skill a device saved is on the server, as the learner's.
                var skills = await db.SkillProfiles.AsNoTracking().Where(k => k.UserProfileId == owner)
                    .Select(k => k.Id).ToListAsync();
                Assert.All(_skills[owner], skill => Assert.Contains(skill.Id, skills));
            }

            foreach (var device in _devices)
            {
                // 7. Nothing is waiting to be sent and nothing is left provisional.
                Assert.Equal(0, await device.PendingAsync());
                Assert.Empty(await device.QueryAsync("SELECT \"TableName\" || ':' || \"Id\" FROM \"_sync_provisional\"",
                    r => r.GetString(0)));
            }

            // 8. Learner 2's device never received learner 1's rows, nor the other way round.
            foreach (var device in _devices)
            {
                var stranger = device.Owner == _learner1 ? _learner2 : _learner1;
                foreach (var (table, rows) in await device.SnapshotAsync())
                    Assert.DoesNotContain(rows, row => row.Contains(stranger, StringComparison.Ordinal));
            }
        }

        private string Pick(List<string> words) => words[_random.Next(words.Count)];

        // A restart gives the device new databases, so new stores.
        private ProfileSteps ProfileStepsOf(SimulatedDevice device)
        {
            if (_profileSteps.TryGetValue(device, out var held) && ReferenceEquals(held.Databases, device.Databases))
                return held.Steps;
            var steps = new ProfileSteps(device);
            _profileSteps[device] = (device.Databases, steps);
            return steps;
        }

        public void Dispose()
        {
            foreach (var device in _devices)
                device.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(_folder))
                Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>What the learner's actions should leave on the server, kept by the test.</summary>
    private sealed class Expected
    {
        public Dictionary<string, int> Answers { get; } = new(StringComparer.Ordinal);
        public List<string> Activities { get; } = [];
        public List<string> Rounds { get; } = [];
        public Dictionary<string, int> NumberAnswers { get; } = new(StringComparer.Ordinal);
        public List<(string Stamp, string Value)> Settings { get; } = [];
    }

    /// <summary>
    /// One migrated scratch database for every seed (each seed has learners of its own) and the
    /// API's registration of what the push endpoint uses.
    /// </summary>
    public sealed class Server : IAsyncLifetime
    {
        private ServiceProvider? _app;

        internal ApplicationOperationPostgresHarness Harness { get; private set; } = null!;

        public async Task InitializeAsync()
        {
            if (ApplicationOperationPostgresServer.SkipReason is not null)
                return;
            Harness = await ApplicationOperationPostgresHarness.CreateAsync("sync_simulation");
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddDbContext<ApplicationDbContext>(options => options
                .UseNpgsql(Harness.ConnectionString)
                .ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift));
            services.AddSingleton<IFileSystemService, Files>();
            services.AddSingleton<ISyncService, NoOpSyncService>();
            services.AddSingleton<LearningResourceRepository>();
            services.AddSingleton<VocabularyProgressRepository>();
            services.AddSingleton<SmartResourceService>();
            services.AddSingleton<VocabularyClassificationBackfillService>();
            services.AddSingleton<DeviceSyncRepairs>();
            services.AddSingleton<SentenceStudio.Api.Media.IScenePhotoStore, SentenceStudio.Api.Tests.Media.InMemoryScenePhotoStore>();
            services.AddScoped<SentenceStudio.Services.Plans.IPlanDateContext>(
                _ => new SentenceStudio.Services.Plans.PlanDateContext(TimeZoneInfo.Utc));
            _app = services.BuildServiceProvider();
        }

        public async Task DisposeAsync()
        {
            _app?.Dispose();
            if (Harness is not null)
                await Harness.DisposeAsync();
        }

        internal SimulatedDevice Device(string name, string owner, string folder) =>
            new(name, owner, folder, Harness, _app!);

        /// <summary>The scene photos the server keeps, by blob name.</summary>
        internal SentenceStudio.Api.Tests.Media.InMemoryScenePhotoStore Photos =>
            (SentenceStudio.Api.Tests.Media.InMemoryScenePhotoStore)_app!.GetRequiredService<SentenceStudio.Api.Media.IScenePhotoStore>();

        /// <summary>A learner with a profile, a skill, three resources and their words, on the server.</summary>
        internal async Task<List<string>> SeedLearnerAsync(string owner, int words)
        {
            var at = DateTime.UtcNow.AddDays(-1);
            await using var db = Harness.NewContext();
            db.UserProfiles.Add(new UserProfile
            {
                Id = owner, Name = "Learner", NativeLanguage = "English", TargetLanguage = "Korean",
                PreferredSessionMinutes = 20, CreatedAt = at,
            });
            db.SkillProfiles.Add(new SkillProfile
            {
                Id = Guid.NewGuid().ToString(), UserProfileId = owner, Title = "Everyday", Language = "Korean",
                CreatedAt = at, UpdatedAt = at,
            });
            var ids = new List<string>(words);
            for (var r = 0; r < 3; r++)
            {
                var resource = new LearningResource
                {
                    Id = Guid.NewGuid().ToString(), UserProfileId = owner, Title = $"Resource {r}", Language = "Korean",
                    CreatedAt = at, UpdatedAt = at,
                };
                db.LearningResources.Add(resource);
                for (var w = 0; w < words / 3; w++)
                {
                    var id = Guid.NewGuid().ToString();
                    ids.Add(id);
                    db.VocabularyWords.Add(new VocabularyWord
                    {
                        Id = id, UserProfileId = owner, TargetLanguageTerm = $"단어{r}-{w}",
                        NativeLanguageTerm = $"word {r}-{w}", Language = "Korean",
                        LexicalUnitType = LexicalUnitType.Word, CreatedAt = at, UpdatedAt = at,
                    });
                    db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
                    {
                        Id = Guid.NewGuid().ToString(), ResourceId = resource.Id, VocabularyWordId = id,
                    });
                }
            }
            await db.SaveChangesAsync();
            return ids;
        }

        private sealed class Files : IFileSystemService
        {
            public string AppDataDirectory => AppContext.BaseDirectory;

            public Task<Stream> OpenAppPackageFileAsync(string filename) => Task.FromResult<Stream>(new MemoryStream());
        }
    }
}

/// <summary>Skips, with the reason, when no scratch PostgreSQL server is configured.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class SimulationTheoryAttribute : TheoryAttribute
{
    public SimulationTheoryAttribute()
    {
        Skip = ApplicationOperationPostgresServer.SkipReason;
    }
}

/// <summary>Skips, with the reason, when no scratch PostgreSQL server is configured.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class SimulationFactAttribute : FactAttribute
{
    public SimulationFactAttribute()
    {
        Skip = ApplicationOperationPostgresServer.SkipReason;
    }
}
