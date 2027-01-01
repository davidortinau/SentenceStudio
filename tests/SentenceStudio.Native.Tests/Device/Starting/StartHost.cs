using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Data.Stores;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device;
using SentenceStudio.Native.Tests.Device.Plans;
using SentenceStudio.Services;
using SentenceStudio.Services.PlanGeneration;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests.Device.Starting;

/// <summary>
/// An install of the app around the start: real device databases, stores and planner, the draft in preferences,
/// and switches for the connection and the AI. <see cref="Open"/> is the app opened again.
/// </summary>
internal sealed class StartHost : IStartConfirmation, IStarterWordWriter, IDisposable
{
    public static readonly string A = Guid.NewGuid().ToString(), B = Guid.NewGuid().ToString();
    public const string EmailA = "jamie@example.test", EmailB = "robin@example.test";

    private readonly string _root = Path.Combine(Path.GetTempPath(), "ss-start-" + Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _provider;

    public StartHost()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(sp => new DeviceDatabases(_root, sp.GetRequiredService<ILoggerFactory>()));
        services.AddSingleton<IUserScopeProvider>(Scope);
        services.AddSingleton<IPreferencesService>(Preferences);
        services.AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Utc));
        services.AddDeviceSliceStores();
        services.AddSingleton<DeterministicPlanBuilder>();
        services.AddSingleton<IDeterministicPlanGenerator, DeterministicPlanGenerator>();
        services.AddSingleton<IPlanCopyProvider, EnglishPlanCopyProvider>();
        services.AddSingleton<NativePlanLeaseFactory>();
        services.AddDevicePlanStores();
        _provider = services.BuildServiceProvider();
        Store = new FailingStore(_provider.GetRequiredService<IStartStore>());
    }

    public TestOwnerScope Scope { get; } = new();
    public TestPreferences Preferences { get; } = new();
    public FailingStore Store { get; }
    public IServiceProvider Services => _provider;
    public IUserProfileStore Profiles => _provider.GetRequiredService<IUserProfileStore>();
    public bool Online { get; set; } = true;
    public bool AiWorks { get; set; } = true;
    public int AiCalls { get; private set; }
    public string DeviceLanguage { get; set; } = "en-US";
    public bool ListsReviewed { get; set; } = true;
    public StartDraft? Draft => StartDraft.FromStored(Preferences.Get(StartDraft.StorageKey, string.Empty));

    public StartPresenter Open() => new(new PreferencesStartDraftStore(Preferences), Store, this, this,
        key => LocalizationManager.Instance.GetString(key, new System.Globalization.CultureInfo("en")), () => DeviceLanguage,
        NullLogger<StartPresenter>.Instance, (learning, explainIn) => StartWords.For(learning, explainIn, ListsReviewed));

    public async Task<StartPresenter> OpenSignedOutAsync()
    {
        Scope.Owner = null;
        var start = Open();
        await start.LoadAsync();
        return start;
    }

    public async Task<StartPresenter> OpenSignedInAsync(string owner, string email)
    {
        Scope.Owner = owner;
        var start = Open();
        await start.EnterAsync(owner, email);
        return start;
    }

    public async Task SignInAsync(StartPresenter start, string owner, string email)
    {
        Scope.Owner = owner;
        await start.EnterAsync(owner, email);
    }

    public int Confirmations { get; private set; }

    Task<bool> IStartConfirmation.ConfirmAsync(string owner, CancellationToken cancellationToken)
    {
        Confirmations++;
        return Task.FromResult(Online);
    }

    public int TriesAgain { get; private set; }

    void IStartConfirmation.TryAgain() => TriesAgain++;

    Task<IReadOnlyList<VocabularyWord>> IStarterWordWriter.WriteAsync(
        string owner, string nativeLanguage, string targetLanguage, CancellationToken cancellationToken)
    {
        AiCalls++;
        return AiWorks
            ? Task.FromResult<IReadOnlyList<VocabularyWord>>(
                [.. new[] { "eins", "zwei", "drei" }.Select(term => new VocabularyWord { TargetLanguageTerm = term, NativeLanguageTerm = term + "!" })])
            : throw new HttpRequestException("no AI");
    }

    /// <summary>What the first sync of an account brings: the profile registering made, unless it was set up.</summary>
    public async Task RegisteredAsync(string owner, string name, string? level = null, string target = "Korean", DateTime? at = null)
    {
        var database = await _provider.GetRequiredService<DeviceDatabases>().ForOwnerAsync(owner, default);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "UserProfile" ("Id", "Name", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes", "TargetCEFRLevel", "CreatedAt")
            VALUES (@id, @name, 'English', @target, 20, @level, @at)
            """, default, ("@id", owner), ("@name", name), ("@target", target), ("@level", level), ("@at", at ?? StartDefaults.NewAccountsFrom.AddDays(1))), default);
    }

    public async Task ExecAsync(string owner, string sql)
    {
        var database = await _provider.GetRequiredService<DeviceDatabases>().ForOwnerAsync(owner, default);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction, sql, default,
            ("@owner", owner), ("@at", DateTime.UtcNow)), default);
    }

    public async Task WordAsync(string owner, string id, string term, string? language = "Korean")
    {
        var database = await _provider.GetRequiredService<DeviceDatabases>().ForOwnerAsync(owner, default);
        await database.WriteAsync((connection, transaction) => connection.ExecuteAsync(transaction,
            """
            INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
            VALUES (@id, @at, @at, @term, 'friend', @language, @owner)
            """, default, ("@id", id), ("@at", DateTime.UtcNow), ("@term", term), ("@language", language), ("@owner", owner)), default);
    }

    public async Task<List<string>> RowsAsync(string owner, string sql)
    {
        var database = await _provider.GetRequiredService<DeviceDatabases>().ForOwnerAsync(owner, default);
        await using var connection = await database.OpenAsync(default);
        return await connection.QueryAsync(sql, r => string.Join("|", Enumerable.Range(0, r.FieldCount)
            .Select(at => r.IsDBNull(at) ? "-" : Convert.ToString(r.GetValue(at), System.Globalization.CultureInfo.InvariantCulture))), default);
    }

    public Task<List<string>> TermsAsync(string owner) =>
        RowsAsync(owner, "SELECT \"TargetLanguageTerm\" FROM \"VocabularyWord\" ORDER BY \"TargetLanguageTerm\"");

    /// <summary>Everything the start writes, its queued changes included.</summary>
    public async Task<List<string>> AllRowsAsync(string owner)
    {
        var rows = new List<string>();
        foreach (var table in new[] { "UserProfile", "LearnerSetting", "SkillProfile", "LearningResource", "VocabularyWord",
                     "ResourceVocabularyMapping" })
            rows.AddRange((await RowsAsync(owner, $"SELECT * FROM \"{table}\" ORDER BY \"Id\"")).Select(row => table + ": " + row));
        rows.AddRange(await RowsAsync(owner, "SELECT \"Kind\", \"RowId\" FROM \"_sync_outbox\" ORDER BY \"Seq\""));
        return rows;
    }

    public void Dispose()
    {
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root))
            Directory.Delete(_root, recursive: true);
    }

    internal sealed class FailingStore(IStartStore store) : IStartStore
    {
        public Task<IReadOnlySet<int>> AddedLevelsAsync(string owner, string language, CancellationToken cancellationToken = default) =>
            store.AddedLevelsAsync(owner, language, cancellationToken);

        public bool Fails { get; set; }

        /// <summary>The app is closed right after the commit: what would follow does not run.</summary>
        public bool ClosesAfterSaving { get; set; }

        /// <summary>Nothing can be read any more once something was saved.</summary>
        public bool LooksFailAfterSaving { get; set; }

        private bool _saved;

        public Task<StartAccount?> LookAsync(string owner, IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
            _saved && LooksFailAfterSaving ? throw new IOException("away") : store.LookAsync(owner, ids, cancellationToken);

        public async Task SaveAsync(StartSave save, CancellationToken cancellationToken = default)
        {
            if (Fails)
                throw new IOException("disk");
            await store.SaveAsync(save, cancellationToken);
            _saved = true;
            if (ClosesAfterSaving)
                throw new IOException("closed");
        }
    }
}
