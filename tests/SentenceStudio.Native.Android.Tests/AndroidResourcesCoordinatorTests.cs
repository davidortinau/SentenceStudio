using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Reflection;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Native;
using SentenceStudio.Native.Android;
using SentenceStudio.Services;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Drives the Android Resources coordinator over the real shared presenter
/// with an in-memory owner-scoped store (no Android UI types involved).
/// </summary>
public sealed class AndroidResourcesCoordinatorTests
{
    private const string Owner = "android-owner-a";

    [Fact]
    public async Task AddWithPastedVocabulary_SavesForOwnerClosesFormAndReportsSuccess()
    {
        var (store, coordinator, _) = Create();
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Empty);

        coordinator.OpenCreate();
        Assert.True(coordinator.IsFormOpen);
        Assert.True(coordinator.IsCreating);
        Assert.Equal("Video", coordinator.FormState.MediaType);
        Assert.Equal("English", coordinator.FormState.Language);

        coordinator.ChangeDraft(NativeResourceField.Title, "Android add");
        coordinator.ChangeDraft(NativeResourceField.Language, "Korean");
        coordinator.PasteTextChanged("강, river\n산, mountain");
        coordinator.Save();

        await Until(() => !coordinator.IsFormOpen);
        Assert.Equal("ResourceAdd_SavedSuccess", coordinator.ListFeedback);
        var created = Assert.Single(store.Created);
        Assert.Equal(Owner, created.Owner);
        Assert.Equal("Android add", created.Draft.Title);
        Assert.Equal(2, created.Draft.StagedVocabulary.Length);
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);
    }

    [Fact]
    public async Task WhereAResourceIsFrom_IsSavedOnlyWhenChosen_AndAMyWordsListHasNoChoice()
    {
        var (store, coordinator, _) = Create();
        store.Add("film", "Film");
        store.Add(SyncIds.MyWords(Owner, "Korean"), "My Words (Korean)", "Vocabulary List");
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);

        coordinator.Open("film");
        await Until(() => coordinator.FormState.Phase == NativeResourceDetailPhase.Ready);
        Assert.True(coordinator.FormState.HasSource);
        Assert.Null(coordinator.FormState.SourceKind);
        coordinator.ChangeDraft(NativeResourceField.SourceKind, WordSources.Class);
        Assert.Equal(WordSources.Class, coordinator.FormState.SourceKind);
        // The empty choice is "not set": the type says it again.
        coordinator.ChangeDraft(NativeResourceField.SourceKind, string.Empty);
        Assert.Null(coordinator.FormState.SourceKind);
        Assert.True(coordinator.CloseForm());
        await Until(() => !coordinator.IsFormOpen);

        coordinator.Open(SyncIds.MyWords(Owner, "Korean"));
        await Until(() => coordinator.FormState.Phase == NativeResourceDetailPhase.Ready);
        Assert.False(coordinator.FormState.HasSource);

        Assert.True(coordinator.CloseForm());
        coordinator.OpenCreate();
        coordinator.ChangeDraft(NativeResourceField.Title, "Lesson");
        coordinator.ChangeDraft(NativeResourceField.SourceKind, WordSources.Class);
        coordinator.Save();
        await Until(() => store.Created.Count == 1);
        Assert.Equal(WordSources.Class, store.Created[0].Draft.SourceKind);
    }

    [Fact]
    public async Task DeleteRequiresConfirmationAndRemovesOnlyTheOwnersResource()
    {
        var (store, coordinator, _) = Create();
        store.Add("r1", "Mine");
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);

        coordinator.Open("r1");
        await Until(() => coordinator.FormState.Phase == NativeResourceDetailPhase.Ready);
        coordinator.ConfirmDelete();
        await Task.Delay(50);
        Assert.Empty(store.Deleted);

        coordinator.RequestDelete();
        Assert.True(coordinator.FormState.ShowDeleteConfirmation);
        coordinator.CancelDelete();
        Assert.False(coordinator.FormState.ShowDeleteConfirmation);

        coordinator.RequestDelete();
        coordinator.ConfirmDelete();
        await Until(() => !coordinator.IsFormOpen);
        Assert.Equal(("r1", Owner), Assert.Single(store.Deleted));
        Assert.Equal("ResourceEdit_DeletedSuccess", coordinator.ListFeedback);
    }

    [Fact]
    public async Task ListRowDelete_AsksNamingTheResourceThenDeletesOnlyThatOwnedRow()
    {
        var (store, coordinator, _) = Create(text: key =>
            key == "Library_DeleteResourceConfirm" ? "Delete \"{0}\"?" : key);
        store.Add("r1", "Mine");
        store.Add("r2", "Keep");
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);

        // Nothing is deleted before the learner confirms, and Cancel deletes nothing.
        coordinator.ConfirmListDelete();
        await Task.Delay(50);
        Assert.Empty(store.Deleted);
        coordinator.RequestListDelete("r1");
        Assert.Equal("r1", coordinator.PendingListDeleteId);
        Assert.Equal("Delete \"Mine\"?", coordinator.ListDeleteMessage);
        coordinator.CancelListDelete();
        Assert.Null(coordinator.ListDeleteMessage);
        await Task.Delay(50);
        Assert.Empty(store.Deleted);

        coordinator.RequestListDelete("r1");
        coordinator.ConfirmListDelete();
        await Until(() => coordinator.ListFeedback is not null);
        Assert.Equal(("r1", Owner), Assert.Single(store.Deleted));
        Assert.Null(coordinator.PendingListDeleteId);
        Assert.Equal("ResourceEdit_DeletedSuccess", coordinator.ListFeedback);
        Assert.Equal("r2", Assert.Single(coordinator.ListState.Items).Id);
    }

    [Fact]
    public async Task ListRowDelete_RefusesSmartResourcesAndAnOpenForm()
    {
        var (store, coordinator, _) = Create();
        store.Add("smart", "Due words");
        store.Smart.Add("smart");
        store.Add("r1", "Mine");
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);

        coordinator.RequestListDelete("smart");
        Assert.Null(coordinator.PendingListDeleteId);
        coordinator.RequestListDelete("missing");
        Assert.Null(coordinator.PendingListDeleteId);
        coordinator.Open("r1");
        await Until(() => coordinator.IsFormOpen);
        coordinator.RequestListDelete("r1");
        Assert.Null(coordinator.PendingListDeleteId);
        Assert.Empty(store.Deleted);
    }

    [Fact]
    public async Task ListRowDelete_BesideTheOpenForm_DeletesAndClosesTheFormItShowed()
    {
        // The Library split view: the list stays beside the open form, so its rows' Delete works.
        var (store, coordinator, _) = Create();
        store.Add("r1", "First");
        store.Add("r2", "Second");
        store.Add("r3", "Third");
        var closes = 0;
        coordinator.FormOpenChanged += open => closes += open ? 0 : 1;
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);
        coordinator.Open("r1");
        await Until(() => coordinator.FormState is { Phase: NativeResourceDetailPhase.Ready, Title: "First" });

        // Another row: deleted, and the open form stays.
        coordinator.RequestListDelete("r2", besideForm: true);
        Assert.Equal("r2", coordinator.PendingListDeleteId);
        Assert.False(coordinator.ListDeleteIsOpenForm);
        coordinator.ConfirmListDelete();
        await Until(() => coordinator.ListFeedback is not null);
        Assert.Equal(("r2", Owner), Assert.Single(store.Deleted));
        Assert.True(coordinator.IsFormOpen);
        Assert.Equal("First", coordinator.FormState.Title);
        Assert.Equal(0, closes);

        // The open row: deleted, and its form closes.
        coordinator.RequestListDelete("r1", besideForm: true);
        Assert.True(coordinator.ListDeleteIsOpenForm);
        coordinator.ConfirmListDelete();
        await Until(() => !coordinator.IsFormOpen);
        Assert.Equal(2, store.Deleted.Count);
        Assert.Equal(("r1", Owner), store.Deleted[1]);
        Assert.Equal(1, closes);
        Assert.Equal("r3", Assert.Single(coordinator.ListState.Items).Id);
    }

    [Fact]
    public async Task AMyWordsListsLanguage_IsFixedInTheForm()
    {
        var (store, coordinator, _) = Create();
        store.Add("mw:1", "My Words (Korean)");
        store.Add("r1", "Mine");
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);

        coordinator.Open("mw:1");
        await Until(() => coordinator.FormState is { Phase: NativeResourceDetailPhase.Ready, Title: "My Words (Korean)" });
        Assert.True(coordinator.FormState.LanguageFixed);
        coordinator.CloseForm();
        coordinator.Open("r1");
        await Until(() => coordinator.FormState is { Phase: NativeResourceDetailPhase.Ready, Title: "Mine" });
        Assert.False(coordinator.FormState.LanguageFixed);
    }

    [Fact]
    public async Task ListRowDelete_BesideAFormWithUnsavedEdits_IsRefusedAndTheFormSaysSo()
    {
        var (store, coordinator, _) = Create();
        store.Add("r1", "First");
        store.Add("r2", "Second");
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);
        coordinator.Open("r1");
        await Until(() => coordinator.FormState is { Phase: NativeResourceDetailPhase.Ready, Title: "First" });
        coordinator.ChangeDraft(NativeResourceField.Title, "First, edited");

        coordinator.RequestListDelete("r2", besideForm: true);
        Assert.Null(coordinator.PendingListDeleteId);
        Assert.Equal("ResourceEdit_SaveBeforeOpeningAnother", coordinator.FormState.ErrorKey);
        Assert.Equal("First, edited", coordinator.FormState.Title);
        Assert.Empty(store.Deleted);
    }

    [Fact]
    public async Task ListRowDelete_WithNoActiveOwnerDeletesNothing()
    {
        var (store, coordinator, preferences) = Create();
        store.Add("r1", "Mine");
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);
        coordinator.RequestListDelete("r1");
        // The learner signed out (or another one signed in) while the dialog asked.
        preferences.Clear();

        coordinator.ConfirmListDelete();
        await Until(() => coordinator.ListFeedback is not null);
        Assert.Empty(store.Deleted);
        Assert.Equal("NativeResources_DeleteFailed", coordinator.ListFeedback);
    }

    [Fact]
    public async Task StarterDuplicateGuardIsReportedWithoutCreatingAnother()
    {
        var (store, coordinator, _) = Create();
        store.StarterResult = NativeResourceMutationResult.AlreadyPresent;
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Empty);

        coordinator.CreateStarter();
        await Until(() => coordinator.ListFeedback is not null);
        Assert.Equal("Resources_StarterExists", coordinator.ListFeedback);
        Assert.Equal(1, store.StarterCalls);
        Assert.Empty(store.Created);
    }

    [Fact]
    public async Task FiltersAndViewModeUseTheSharedPresenterAndPersistTheMode()
    {
        var (store, coordinator, preferences) = Create();
        store.Add("v", "Video one");
        store.Add("a", "Article one", mediaType: "Article");
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);

        coordinator.FilterType("Article");
        Assert.Equal("a", Assert.Single(coordinator.ListState.Items).Id);
        coordinator.FilterType(null);
        coordinator.Search("zzz");
        Assert.Equal(NativeResourceListPhase.NoMatches, coordinator.ListState.Phase);
        coordinator.SetViewMode(NativeResourceViewMode.List);
        Assert.Equal("list", preferences.Get("resources-view-mode", string.Empty));
    }

    [Fact]
    public async Task MissingOwnerFailsClosedWithoutOpeningAForm()
    {
        var (store, coordinator, preferences) = Create(activate: false);
        coordinator.OnBrowserAppeared();
        await Task.Delay(50);
        coordinator.OpenCreate();
        Assert.False(coordinator.IsFormOpen);
        Assert.Equal(0, store.ListCalls);
        Assert.Empty(store.Created);
        Assert.Equal(string.Empty,
            preferences.Get(ActiveProfile.PreferenceKey, string.Empty));
    }

    [Fact]
    public async Task OpeningAResourceShowsItsStudyHistoryAndCreatingShowsNone()
    {
        // Issue #219: the open form carries the shared owner-scoped history read from SQLite.
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var services = new ServiceCollection()
            .AddDbContext<ApplicationDbContext>(options => options.UseSqlite(connection))
            .AddLogging()
            .AddSingleton<ResourceStudySummaryService>()
            .BuildServiceProvider();
        using (var scope = services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.Database.EnsureCreated();
            db.LearningResources.Add(new LearningResource
            {
                Id = "r1", Title = "Mine", UserProfileId = Owner, Language = "Korean",
            });
            db.DailyPlanCompletions.Add(new DailyPlanCompletion
            {
                Id = "c1", UserProfileId = Owner, ResourceId = "r1", PlanItemId = "p1",
                ActivityType = "Reading", Date = new DateTime(2026, 11, 12), MinutesSpent = 9,
                IsCompleted = true,
            });
            db.SaveChanges();
        }
        var (store, coordinator, _) = Create(study: (userScope, preferences) =>
            new NativeResourceStudyHistory(userScope, preferences,
                new EfNativeResourceStudySummaries(services.GetRequiredService<ResourceStudySummaryService>()),
                NullLogger<NativeResourceStudyHistory>.Instance));
        store.Add("r1", "Mine");
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);

        coordinator.Open("r1");
        await Until(() => coordinator.FormState.Phase == NativeResourceDetailPhase.Ready);

        var study = coordinator.FormState.Study;
        Assert.Equal(NativeResourceStudyPhase.Ready, study.Phase);
        Assert.Equal("r1", study.ResourceId);
        Assert.Equal(1, study.Summary!.SessionCount);
        Assert.Equal(9, study.Summary.TotalMinutes);

        coordinator.CloseForm();
        Assert.Equal(NativeResourceStudyPhase.Idle, coordinator.FormState.Study.Phase);
        coordinator.OpenCreate();
        Assert.Equal(NativeResourceStudyPhase.Idle, coordinator.FormState.Study.Phase);
    }

    [Fact]
    public async Task BesideTheList_AnotherRowReplacesTheOpenForm_UnlessItHoldsEdits()
    {
        // The Library split view (iOS AppResourcesBrowser.OpenAsync): the list stays beside the
        // form, so a second row opens in its place; unsaved edits stay and the form says so.
        var (store, coordinator, _) = Create();
        store.Add("r1", "First");
        store.Add("r2", "Second");
        var closes = 0;
        coordinator.FormOpenChanged += open => closes += open ? 0 : 1;
        coordinator.OnBrowserAppeared();
        await Until(() => coordinator.ListState.Phase == NativeResourceListPhase.Populated);

        coordinator.Open("r1");
        await Until(() => coordinator.FormState is { Phase: NativeResourceDetailPhase.Ready, Title: "First" });
        coordinator.Open("r2");
        await Until(() => coordinator.FormState is { Phase: NativeResourceDetailPhase.Ready, Title: "Second" });
        Assert.True(coordinator.IsFormOpen);
        // The replaced form did not report a close (the shell would leave the list).
        Assert.Equal(0, closes);

        coordinator.ChangeDraft(NativeResourceField.Title, "Second, edited");
        coordinator.Open("r1");
        await Until(() => coordinator.FormState.ErrorKey == "ResourceEdit_SaveBeforeOpeningAnother");
        Assert.Equal("Second, edited", coordinator.FormState.Title);
    }

    [Fact]
    public void RouteAndShellSourcesExposeResourcesWithStableTags()
    {
        var browser = Source("AndroidSliceShell.Resources.Compose.cs");
        var form = Source("AndroidSliceShell.ResourceForm.Compose.cs");
        var compose = Source("AndroidSliceShell.Compose.cs");
        foreach (var tag in new[]
        {
            "NativeAccess.ResourceSearch", "NativeAccess.ResourceType",
            "NativeAccess.ResourceLanguage", "native.resources.view.grid",
            "native.resources.view.list", "native.resources.empty.add",
            "native.resources.empty.starter", "native.resources.add",
        })
            Assert.Contains(tag, browser);
        // The Library tab hosts the Resources page; Study keeps the Dashboard tab id.
        var tabs = Source("AndroidSliceShell.Tabs.Compose.cs");
        Assert.Contains("NativeAccess.DashboardTab", tabs);
        Assert.Contains("\"native.tab.library\"", tabs);
        Assert.Contains("\"native.library.row.resources\"", tabs);
        foreach (var tag in new[]
        {
            "NativeAccess.ResourceTitle", "NativeAccess.ResourceSave",
            "native.resources.form.delete.menu", "native.resources.edit.delete.confirm",
            "native.resources.edit.quick.search", "native.resources.edit.generate",
            "native.resources.form.vocabulary.paste", "native.resources.form.vocabulary.import",
            "native.resources.form.vocabulary.file",
        })
            Assert.Contains(tag, form);
        Assert.Contains("NativeDestination.Resources => RenderResources(palette)", compose);
        Assert.DoesNotContain("Android.Widget", browser + form);
        Assert.DoesNotContain("AppCompat", browser + form);
    }

    private static (FakeStore Store, AndroidResourcesCoordinator Coordinator,
        ScratchPreferences Preferences) Create(bool activate = true,
        Func<DeviceUserScopeProvider, IPreferencesService, NativeResourceStudyHistory>? study = null,
        Func<string, string>? text = null)
    {
        var preferences = new ScratchPreferences();
        var scope = new DeviceUserScopeProvider();
        if (activate)
        {
            preferences.Set(ActiveProfile.PreferenceKey, Owner);
            scope.SetActiveUser(Owner);
        }
        var store = new FakeStore();
        var presenter = new NativeResourcePresenter(scope, preferences, store,
            new OfflineSync(), new ServiceCollection()
                .AddSingleton<IPreferencesService>(preferences)
                .AddSentenceStudioNativeSlice()
                .BuildServiceProvider()
                .GetRequiredService<NativePendingWrites>(),
            NullLogger<NativeResourcePresenter>.Instance);
        return (store, new AndroidResourcesCoordinator(presenter,
            NullLogger.Instance, text ?? (key => key), study?.Invoke(scope, preferences)), preferences);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
            await Task.Delay(10);
        Assert.True(condition());
    }

    private static string Source(string name)
    {
        var root = typeof(AndroidResourcesCoordinatorTests).Assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
        return File.ReadAllText(Path.Combine(root, name));
    }

    private sealed class OfflineSync : INativeSyncReadiness
    {
        public Task<NativeSyncOutcome> SynchronizeAsync(
            string userId, CancellationToken cancellationToken) =>
            Task.FromResult(NativeSyncOutcome.Offline);
    }

    private sealed class ScratchPreferences : IPreferencesService
    {
        private readonly ConcurrentDictionary<string, object> _values = new();
        public T Get<T>(string key, T defaultValue) =>
            _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;
        public void Set<T>(string key, T value) => _values[key] = value!;
        public void Remove(string key) => _values.TryRemove(key, out _);
        public void Clear() => _values.Clear();
    }

    private sealed class FakeStore : INativeResourceStore
    {
        private static readonly DateTime Stamp = new(2026, 10, 1, 10, 0, 0, DateTimeKind.Utc);
        private readonly Dictionary<string, NativeResourceDetail> _resources = new();

        public List<(string Owner, NativeResourceDraft Draft)> Created { get; } = [];
        public List<(string Id, string Owner)> Deleted { get; } = [];
        public NativeResourceMutationResult StarterResult { get; set; } =
            NativeResourceMutationResult.Success;
        public int StarterCalls { get; private set; }
        public int ListCalls { get; private set; }
        public HashSet<string> Smart { get; } = [];

        public void Add(string id, string title, string mediaType = "Video") =>
            _resources[id] = new NativeResourceDetail(id, title, null, null, mediaType,
                "Korean", null, false, Stamp, Stamp, false, null, false, null, 0,
                new ResourceMetadataSnapshot(Stamp, title, null, null, "stamp"));

        public Task<IReadOnlyList<NativeResourceItem>> ListAsync(
            string owner, CancellationToken cancellationToken)
        {
            Assert.Equal(Owner, owner);
            ListCalls++;
            return Task.FromResult<IReadOnlyList<NativeResourceItem>>(_resources.Values
                .Select(resource => new NativeResourceItem(resource.Id, resource.Title,
                    resource.Description, resource.Tags, resource.MediaType,
                    resource.Language, Smart.Contains(resource.Id), resource.CreatedAt,
                    resource.UpdatedAt))
                .ToArray());
        }

        public Task<NativeResourceDetail?> GetAsync(
            string owner, string resourceId, CancellationToken cancellationToken)
        {
            Assert.Equal(Owner, owner);
            return Task.FromResult(_resources.GetValueOrDefault(resourceId));
        }

        public Task<ResourceMetadataUpdateResult> SaveMetadataAsync(
            string owner, string resourceId, ResourceMetadataSnapshot original,
            string title, string? description, string? tags,
            CancellationToken cancellationToken) =>
            Task.FromResult(ResourceMetadataUpdateResult.Success);

        public Task<NativeResourceCreateResult> CreateAsync(
            string owner, NativeResourceDraft draft, CancellationToken cancellationToken)
        {
            Created.Add((owner, draft));
            Add("created", draft.Title);
            return Task.FromResult(new NativeResourceCreateResult(
                NativeResourceMutationResult.Success, "created"));
        }

        public Task<NativeResourceMutationResult> DeleteAsync(
            string owner, string resourceId, CancellationToken cancellationToken)
        {
            Deleted.Add((resourceId, owner));
            _resources.Remove(resourceId);
            return Task.FromResult(NativeResourceMutationResult.Success);
        }

        public Task<NativeResourceCreateResult> CreateStarterAsync(
            string owner, CancellationToken cancellationToken)
        {
            StarterCalls++;
            return Task.FromResult(new NativeResourceCreateResult(StarterResult));
        }
    }
}
