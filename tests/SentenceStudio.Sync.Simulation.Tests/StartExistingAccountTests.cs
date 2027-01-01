using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using SentenceStudio.Api.Tests.AppOperations;
using SentenceStudio.Contracts.Profiles;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Sync.Simulation.Tests;

/// <summary>
/// An account that exists is never changed except for what it was asked: each kind of account with each kind of draft,
/// through the whole start, on the web and on a device whose changes are then synced. Every row it had is compared.
/// </summary>
public sealed class StartExistingAccountTests(SyncSimulationTests.Server server) : IClassFixture<SyncSimulationTests.Server>
{
    private static readonly string[] Traces = ["nothing", "word", "deleted word", "skill", "resource", "diary", "level", "finished"];
    private static readonly string[] Drafts = ["none", "languages", "tapped", "another's", "another language", "the same language", "setting up"];
    private static readonly string[] Tables =
        ["UserProfile", "LearnerSetting", "SkillProfile", "LearningResource", "VocabularyWord", "ResourceVocabularyMapping", "DiaryEntry", "VocabularyProgress", "SyncHiddenRow"];

    public static TheoryData<string, bool> Cases()
    {
        var cases = new TheoryData<string, bool>();
        foreach (var profile in new[] { "whole", "new", "no native", "no target", "no language", "no profile" })
            foreach (var onDevice in new[] { false, true })
                cases.Add(profile, onDevice);
        return cases;
    }

    [SimulationTheory]
    [MemberData(nameof(Cases))]
    public async Task An_existing_account_is_changed_only_where_it_was_asked(string profile, bool onDevice)
    {
        var wrong = new List<string>();
        foreach (var trace in Traces)
            foreach (var draft in Drafts)
                foreach (var yes in draft is "tapped" or "another's" ? new[] { true, false } : [true])
                {
                    // Without a trace and a profile it is a new account, and a start under way may have made the skill and the
                    // level. A device does not know of a deleted word.
                    if (profile == "no profile" && trace == "nothing" || draft == "setting up" && (trace is "nothing" or "skill" or "level"
                            || trace == "deleted word" && onDevice && profile is ("new" or "no profile")))
                        continue;
                    if (await RunAsync(profile, trace, draft, yes, onDevice) is { } problem)
                        wrong.Add($"{trace}, draft {draft}, {(yes ? "yes" : "no")}: {problem}");
                }
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    private async Task<string?> RunAsync(string profile, string trace, string kind, bool yes, bool onDevice)
    {
        var owner = Guid.NewGuid().ToString();
        await SeedAsync(owner, profile, trace);
        var drafts = new Drafted { Draft = DraftOf(kind) };
        using var phone = onDevice ? server.Device("phone", owner, Folder()) : null;
        if (phone is not null)
            await phone.SyncAsync();
        var before = await RowsAsync(owner);

        await using var services = new ServiceCollection().AddDbContext<ApplicationDbContext>(options => options
            .UseNpgsql(server.Harness.ConnectionString).ConfigureWarnings(ApplicationOperationPostgresHarness.IgnoreKnownLegacyTimestampDrift)).BuildServiceProvider();
        IStartStore store = phone is null ? new StartRepository(services, NullLogger<StartRepository>.Instance) : phone.Start;
        var start = new StartPresenter(drafts, store, drafts, drafts, key => key, () => "en-US", NullLogger<StartPresenter>.Instance,
            (learning, explainIn) => StartWords.For(learning, explainIn, showUnreviewed: true));
        (string? Learning, string? ExplainIn) asked = default;
        var (agreed, tapped) = (false, kind is "tapped" or "another's");
        await start.EnterAsync(owner, "me@example.test");
        for (var turn = 0; start.State.Step != StartStep.Done; turn++)
        {
            if (turn > 8 || start.State.Problem != StartProblem.None)
                return $"stopped at {start.State.Step}, {start.State.Problem}";
            switch (start.State.Step)
            {
                case StartStep.Question:
                    agreed = yes;
                    await start.AnswerAsync(yes);
                    break;
                case StartStep.Open:
                    asked = (start.State.AsksLearning ? start.State.Learning : asked.Learning, start.State.AsksExplainIn ? start.State.ExplainIn : asked.ExplainIn);
                    await start.StartAsync();
                    break;
                default:
                    await start.SkipWordsAsync();
                    break;
            }
        }
        // What a draft had chosen before for a language the account lacks is an answer too.
        // Not one that is the account's other language already.
        if (kind != "none" && (kind != "another's" || agreed))
        {
            var (chosen, had) = (Drafted.Of(kind), before.GetValueOrDefault("UserProfile " + owner));
            asked = (asked.Learning ?? (had?["NativeLanguage"] == chosen.Learning ? null : chosen.Learning),
                asked.ExplainIn ?? (had?["TargetLanguage"] == chosen.ExplainIn ? null : chosen.ExplainIn));
        }
        if (phone is not null)
            await phone.SyncAsync();
        var after = await RowsAsync(owner);

        foreach (var (key, row) in before)
        {
            if (!after.TryGetValue(key, out var now))
            {
                // A deleted word comes back when it was tapped and agreed to.
                if (key.StartsWith("SyncHiddenRow", StringComparison.Ordinal) && tapped && agreed)
                    continue;
                return $"{key} is gone";
            }
            foreach (var (column, value) in row)
                if (now[column] != value && !(key.StartsWith("UserProfile", StringComparison.Ordinal) && value == ""
                        && (column == "NativeLanguage" && now[column] == asked.ExplainIn || column == "TargetLanguage" && now[column] == asked.Learning)))
                    return $"{key} {column}: '{value}' became '{now[column]}', asked {asked}";
        }
        var made = after.Keys.Except(before.Keys).Where(key => !after[key].TryGetValue("IsSmartResource", out var smart) || smart != "True")
            .Where(key => !key.StartsWith("ResourceVocabularyMapping", StringComparison.Ordinal)).ToList();
        made.RemoveAll(key => key.StartsWith("LearnerSetting", StringComparison.Ordinal) && after[key]["Name"] == LearnerSettings.StartFinished);
        if (profile == "no profile" && made.Remove("UserProfile " + owner)
            && after["UserProfile " + owner] is var fresh && (fresh["NativeLanguage"] != asked.ExplainIn || fresh["TargetLanguage"] != asked.Learning))
            return $"the new profile has {fresh["NativeLanguage"]} and {fresh["TargetLanguage"]}, asked {asked}";
        if (after.TryGetValue("UserProfile " + owner, out var whole) && whole["PreferredSessionMinutes"] is not ("45" or "20"))
            return $"{whole["PreferredSessionMinutes"]} minutes";
        if (tapped && agreed)
            made.RemoveAll(key => key.StartsWith("LearningResource", StringComparison.Ordinal) && after[key]["SourceKind"] != ""
                || key.StartsWith("VocabularyWord", StringComparison.Ordinal) && after[key]["TargetLanguageTerm"] is "물" or "왜");
        return made.Count == 0 ? null : "made " + string.Join(", ", made.Select(key => key + " " + string.Join("|", after[key].Values)));
    }

    private static StartDraft? DraftOf(string kind) => kind == "none" ? null : Drafted.Of(kind);

    private async Task SeedAsync(string owner, string profile, string trace)
    {
        var at = new DateTime(2026, 5, 1, 8, 0, 0, DateTimeKind.Utc);
        await using var db = server.Harness.NewContext();
        if (profile != "no profile")
            db.UserProfiles.Add(new UserProfile { Id = owner, Name = "Jamie", Email = "me@example.test", CreatedAt = profile == "new" ? StartDefaults.NewAccountsFrom.AddDays(1) : at, DisplayLanguage = "Korean",
                NativeLanguage = profile is "no native" or "no language" ? "" : "German", TargetLanguage = profile is "no target" or "no language" ? "" : "Spanish",
                PreferredSessionMinutes = 45, TargetCEFRLevel = "B2", TargetLanguages = "Spanish,French", VocabQuizShowTextWithPhoto = true });
        if (trace is "word" or "deleted word")
        {
            db.VocabularyWords.Add(new VocabularyWord { Id = "w" + owner, UserProfileId = owner, TargetLanguageTerm = "물", NativeLanguageTerm = "my water",
                Language = "Korean", LexicalUnitType = LexicalUnitType.Word, CreatedAt = at, UpdatedAt = at });
            db.VocabularyProgresses.Add(new VocabularyProgress { UserId = owner, VocabularyWordId = "w" + owner, TotalAttempts = 4, MasteryScore = 0.5f });
        }
        if (trace == "skill")
            db.SkillProfiles.Add(new SkillProfile { Id = "s" + owner, UserProfileId = owner, Title = "Talking", Language = "Spanish", CreatedAt = at, UpdatedAt = at });
        if (trace == "resource")
            db.LearningResources.Add(new LearningResource { Id = "r" + owner, UserProfileId = owner, Title = "Mine", MediaType = "Vocabulary List", Language = "Spanish", CreatedAt = at, UpdatedAt = at });
        if (trace == "diary")
            db.DiaryEntries.Add(new DiaryEntry { Id = "d" + owner, UserProfileId = owner, Content = "Day one", Language = "Korean", CreatedAt = at, UpdatedAt = at });
        if (trace is "level" or "finished")
        {
            var (language, name) = trace == "level" ? ("Spanish", LearnerSettings.CurrentLevel) : (LearnerSettings.AllLanguages, LearnerSettings.StartFinished);
            db.LearnerSettings.Add(new LearnerSetting { Id = SyncIds.LearnerSetting(owner, language, name), UserProfileId = owner, Language = language, Name = name,
                Value = trace == "level" ? new LanguageLevel(LanguageLevelScales.Cefr, "B2").Stored : LearnerSettings.Yes, UpdatedAt = at });
        }
        await db.SaveChangesAsync();
        if (trace == "deleted word")
            await HiddenRows.HideWordAsync(db, owner, "w" + owner, at, default);
    }

    /// <summary>Every row of the learner's on the server, whole, but for when it was last changed.</summary>
    private async Task<Dictionary<string, Dictionary<string, string>>> RowsAsync(string owner)
    {
        var rows = new Dictionary<string, Dictionary<string, string>>();
        await using var connection = new NpgsqlConnection(server.Harness.ConnectionString);
        await connection.OpenAsync();
        foreach (var table in Tables)
        {
            var mine = table switch
            {
                "UserProfile" => "\"Id\" = @owner",
                "VocabularyProgress" => "\"UserId\" = @owner",
                "SyncHiddenRow" => "\"OwnerId\" = @owner",
                "ResourceVocabularyMapping" => "\"ResourceId\" IN (SELECT \"Id\" FROM \"LearningResource\" WHERE \"UserProfileId\" = @owner AND NOT \"IsSmartResource\")",
                _ => "\"UserProfileId\" = @owner",
            };
            await using var command = new NpgsqlCommand($"SELECT * FROM \"{table}\" WHERE {mine}", connection);
            command.Parameters.AddWithValue("owner", owner);
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                rows[table + " " + reader[table == "SyncHiddenRow" ? "RowId" : "Id"]] = Enumerable.Range(0, reader.FieldCount)
                    .Where(at => reader.GetName(at) is not ("UpdatedAt" or "ServerVersion"))
                    .ToDictionary(reader.GetName, at => reader.IsDBNull(at) ? "" : Convert.ToString(reader.GetValue(at), System.Globalization.CultureInfo.InvariantCulture)!);
        }
        return rows;
    }

    private static string Folder() => Path.Combine(Path.GetTempPath(), "ss-sync-simulation", $"existing-{Guid.NewGuid():N}");

    private sealed class Drafted : IStartDraftStore, IStartConfirmation, IStarterWordWriter
    {
        public StartDraft? Draft { get; set; }

        public static StartDraft Of(string kind) => kind switch
        {
            "languages" => StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true },
            "tapped" => StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, Tapped = ["물", "왜"] },
            "another's" => StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, Tapped = ["물", "왜"], For = "somebody else" },
            "another language" => StartDraft.New("French", "Italian") with { LanguagesChosen = true, WordsDone = true },
            // Each is the other side of the account.
            "the same language" => StartDraft.New("German", "Spanish") with { LanguagesChosen = true, WordsDone = true },
            _ => StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, SettingUp = true },
        };

        public Task<StartDraft?> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(Draft);

        public Task WriteAsync(StartDraft draft, CancellationToken cancellationToken = default)
        {
            Draft = draft;
            return Task.CompletedTask;
        }

        public Task RemoveAsync(CancellationToken cancellationToken = default)
        {
            Draft = null;
            return Task.CompletedTask;
        }

        public Task<bool> ConfirmAsync(string owner, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<IReadOnlyList<VocabularyWord>> WriteAsync(string owner, string nativeLanguage, string targetLanguage, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<VocabularyWord>>([new VocabularyWord { TargetLanguageTerm = "starter", NativeLanguageTerm = "starter" }]);
    }
}
