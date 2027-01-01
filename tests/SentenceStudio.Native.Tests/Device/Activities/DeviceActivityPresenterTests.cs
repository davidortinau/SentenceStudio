using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Abstractions;
using SentenceStudio.Contracts.Sync;
using SentenceStudio.Data;
using SentenceStudio.DeviceData;
using SentenceStudio.Native.Device;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native.Tests.Device.Activities;

/// <summary>
/// The activities on the device build's wiring (docs/nativeaot-phase2-plan.md, batch C): the real
/// slice registration with the device stores and no <c>ApplicationDbContext</c> anywhere, a real
/// device database, and the real presenters. Each activity of the batch is resolved and run far
/// enough to read and write its storage; the Reading and Matching journeys check the rows and the
/// changes queued for the server.
/// </summary>
public sealed class DeviceActivityPresenterTests : IDisposable
{
    private const string Owner = DeviceTestDatabase.OwnerA;
    private const string Transcript = "오늘은 날씨가 좋아요. 저는 공원에 가요! 친구를 만나요.";
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private readonly DeviceTestDatabase _db = new();
    private readonly NativeSliceFixture.ScratchPreferences _preferences = new();
    private readonly Translator _translator = new("park");
    private readonly ScratchTranslationAi _translationAi = new(Owner);
    private readonly ServiceProvider _provider;
    private readonly ServiceCollection _services = new();

    private readonly Xunit.Abstractions.ITestOutputHelper _output;

    public DeviceActivityPresenterTests(Xunit.Abstractions.ITestOutputHelper output)
    {
        _output = output;
        var scope = new DeviceUserScopeProvider();
        scope.SetActiveUser(Owner);
        _preferences.Set(ActiveProfile.PreferenceKey, Owner);
        var services = _services;
        services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Warning).AddProvider(new OutputLogger(output)));
        services.AddSingleton<SpeechVoicePreferences>();
        // What the iOS head registers besides the slice (NativeServices.cs), platform services aside.
        services.AddSingleton<VocabularyQuizPreferences>();
        services.AddSingleton<DeviceStudySettings>();
        services.AddSingleton<VocabQuizLaunchValidator>();
        services.AddSingleton<SentenceStudio.Services.PlanGeneration.DeterministicPlanBuilder>();
        services.AddSingleton<IDeterministicPlanGenerator, DeterministicPlanGenerator>();
        // The head's sign-in service (registered with an API origin); never called here.
        services.AddSingleton(System.Reflection.DispatchProxy.Create<IAuthService, NotCalled>());
        services.AddSingleton<IPostLoginRouter, PostLoginRouter>();
        // The head still registers the EF repositories; on the device build any service that
        // reaches one fails here by name.
        foreach (var repository in EfRepositories)
            services.AddSingleton(repository, _ => throw new InvalidOperationException($"{repository.Name} reached on the device build."));
        services.AddSingleton<IPreferencesService>(_preferences);
        services.AddSingleton<IConnectivityService>(new Online());
        services.AddSingleton<IFileSystemService>(new Files(Path.Combine(Path.GetTempPath(), "ss-device-activities")));
        services.AddSingleton(scope);
        services.AddSingleton<IUserScopeProvider>(scope);
        services.AddTransient<IPlanDateContext>(_ => new PlanDateContext(TimeZoneInfo.Utc));
        services.AddSingleton<IOwnerBoundNativeAiGateway>(_translator);
        services.AddSingleton(_db.Databases);
        services.AddSentenceStudioNativeSliceCore();
        // The head's registrations, in its order (NativeServices.cs).
        services.AddDeviceSliceStores();
        services.AddDeviceStudyStores();
        services.AddDevicePlanStores();
        services.AddDeviceQuizStores();
        services.AddDeviceAnswerStores();
        services.AddDeviceProfileStores();
        services.AddDeviceLibraryStores();
        services.AddDeviceActivityStores();
        services.AddDeviceActivityTableStores();
        _provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
    }

    public class NotCalled : System.Reflection.DispatchProxy
    {
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args) =>
            throw new NotSupportedException($"{targetMethod?.Name} is not used by this test.");
    }

    private static readonly Type[] EfRepositories =
    [
        typeof(UserProfileRepository), typeof(LearningResourceRepository), typeof(SkillProfileRepository),
        typeof(UserActivityRepository), typeof(StreamHistoryRepository), typeof(VocabularyProgressRepository),
        typeof(VocabularyLearningContextRepository), typeof(ApplicationDbContext),
    ];

    public void Dispose()
    {
        _provider.Dispose();
        _db.Dispose();
    }

    private async Task SeedAsync(params string[] words)
    {
        // The helper makes the learner's resource only with words, so one that is in no text always comes along.
        await _db.SeedLearnerAsync(Owner, "LearnerLed", [.. words, "filler"]);
        await _db.ExecAsync(Owner,
            "UPDATE \"LearningResource\" SET \"Title\" = 'Reading passage', \"MediaType\" = 'Text', \"Transcript\" = @text",
            ("@text", Transcript));
    }

    private static string Resource => "resource-" + Owner[..8];

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow);

    /// <summary>A plan card for the activity on today's plan (Choose My Own is DeviceAdHocSessionTests').</summary>
    private async Task<NativeActivityLaunch> PlanLaunchAsync(string route)
    {
        var definition = NativeActivityCatalog.ForRoute(route)!;
        var now = DateTime.UtcNow;
        await _db.ExecAsync(Owner,
            """
            INSERT OR IGNORE INTO "DailyPlan" ("Id", "UserProfileId", "Date", "GeneratedAtUtc", "Strategy", "CreatedAt", "UpdatedAt", "Language")
            VALUES ('plan-1', @owner, @date, @now, 'test', @now, @now, 'Korean');
            INSERT INTO "DailyPlanCompletion" ("Id", "UserProfileId", "Date", "PlanItemId", "ActivityType", "ResourceId", "IsCompleted",
                "MinutesSpent", "EstimatedMinutes", "Priority", "TitleKey", "DescriptionKey", "Rationale", "CreatedAt", "UpdatedAt", "Language")
            VALUES (@id, @owner, @date, @id, @type, @resource, 0, 0, 10, 1, 't', 'd', 'r', @now, @now, 'Korean')
            """, ("@owner", Owner), ("@date", Today.ToString("yyyy-MM-dd")), ("@now", now), ("@id", "item-" + route),
            ("@type", definition.TimerType.ToString()), ("@resource", Resource));
        return new NativeActivityLaunch(route, Owner, Today, "item-" + route, [Resource], null, [], false, Resource,
            definition.TimerType);
    }

    private T Resolve<T>() where T : notnull
    {
        using var scope = _provider.CreateScope();
        return ActivatorUtilities.CreateInstance<T>(scope.ServiceProvider);
    }

    /// <summary>
    /// Every service the device build registers (presenters, coordinators, stores, workflows)
    /// resolves with no <c>ApplicationDbContext</c> registered: none still reaches EF on the device.
    /// </summary>
    [Fact]
    public void Every_registered_service_resolves_without_an_application_db_context()
    {
        // The head with an API origin: the device sync client too (it signs in and syncs).
        var services = new ServiceCollection();
        foreach (var descriptor in _services)
            ((ICollection<ServiceDescriptor>)services).Add(descriptor);
        services.AddDeviceSync(Path.Combine(Path.GetTempPath(), "ss-device-resolve"), new Uri("http://sync.invalid/"));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        var failures = new List<string>();
        foreach (var type in services.Select(d => d.ServiceType)
                     .Where(t => !t.IsGenericTypeDefinition && !EfRepositories.Contains(t)).Distinct())
        {
            try
            {
                // The registration the app gets: the last, so the device stores replace the slice's EF ones.
                _ = scope.ServiceProvider.GetService(type);
            }
            catch (Exception ex)
            {
                failures.Add($"{type.FullName}: {ex.Message}");
            }
        }
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    /// <summary>
    /// YouTube import on the device build reads the profile and saves the video from the device
    /// database: the EF repositories registered above throw if it reaches one.
    /// </summary>
    [Fact]
    public async Task YouTube_import_saves_on_the_device_database_without_ef()
    {
        await SeedAsync("w1");
        var import = _provider.GetRequiredService<SentenceStudio.Native.Features.Import.INativeYouTubeImport>();
        Assert.Equal("Korean", await import.GetTargetLanguageAsync(Owner, default));
        var saved = await import.SaveResourceAsync(Owner,
            new SentenceStudio.Native.Features.Import.NativeYouTubeResourceDraft(
                "A video", "https://www.youtube.com/watch?v=abc", "자막", "Korean"), default);
        Assert.False(string.IsNullOrEmpty(saved.ResourceId));
        var queued = await _db.OutboxAsync(Owner);
        Assert.Contains(queued, q => q.Kind == SyncChangeKinds.ResourceCreate && q.Row == saved.ResourceId);
    }

    /// <summary>
    /// A container lookup does not show in resolution, so this reads the code: no implementation
    /// the device build registers (or any type nested in it, such as an async state machine) asks
    /// the container for an EF repository or <c>ApplicationDbContext</c> while it runs.
    /// </summary>
    [Fact]
    public void No_device_registration_looks_up_ef_at_run_time()
    {
        var services = new ServiceCollection();
        foreach (var descriptor in _services)
            ((ICollection<ServiceDescriptor>)services).Add(descriptor);
        services.AddDeviceSync(Path.Combine(Path.GetTempPath(), "ss-device-scan"), new Uri("http://sync.invalid/"));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var scope = provider.CreateScope();
        // The registration the app gets for each service type: the last one.
        var implementations = new HashSet<Type>();
        foreach (var type in services.Select(d => d.ServiceType)
                     .Where(t => !t.IsGenericTypeDefinition && !EfRepositories.Contains(t)).Distinct())
        {
            var last = services.Last(d => d.ServiceType == type);
            var implementation = last.ImplementationType ?? last.ImplementationInstance?.GetType()
                ?? scope.ServiceProvider.GetService(type)?.GetType();
            if (implementation?.Assembly.GetName().Name?.StartsWith("SentenceStudio", StringComparison.Ordinal) == true)
                implementations.Add(implementation);
        }
        var failures = implementations.SelectMany(EfLookups).Distinct().OrderBy(f => f).ToList();
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    private static IEnumerable<string> EfLookups(Type type)
    {
        const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
            | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
        foreach (var t in new[] { type }.Concat(type.GetNestedTypes(all)))
        {
            foreach (var method in t.GetMethods(all).Cast<System.Reflection.MethodBase>().Concat(t.GetConstructors(all)))
            {
                var il = method.GetMethodBody()?.GetILAsByteArray();
                if (il is null)
                    continue;
                for (var i = 0; i + 4 < il.Length; i++)
                {
                    // call (0x28) / callvirt (0x6F) followed by a method token.
                    if (il[i] != 0x28 && il[i] != 0x6F)
                        continue;
                    var token = BitConverter.ToInt32(il, i + 1);
                    System.Reflection.MethodBase? callee;
                    try
                    {
                        callee = t.Module.ResolveMethod(token,
                            t.IsGenericType ? t.GetGenericArguments() : null,
                            method.IsGenericMethod ? method.GetGenericArguments() : null);
                    }
                    catch (ArgumentException)
                    {
                        continue;
                    }
                    if (callee is System.Reflection.MethodInfo { IsGenericMethod: true } generic
                        && generic.Name is "GetRequiredService" or "GetService"
                        && generic.GetGenericArguments().FirstOrDefault(EfRepositories.Contains) is { } ef)
                        yield return $"{type.FullName} ({method.Name}) looks up {ef.Name}";
                }
            }
        }
    }

    [Fact]
    public async Task Every_activity_of_the_batch_resolves_without_an_application_db_context()
    {
        await SeedAsync("w1", "w2");
        using var scope = _provider.CreateScope();
        var services = scope.ServiceProvider;

        using var cloze = services.GetRequiredService<NativeClozePresenter>();
        using var matching = services.GetRequiredService<NativeMatchingPresenter>();
        using var translation = services.GetRequiredService<NativeTranslationPresenter>();
        using var writing = services.GetRequiredService<NativeWritingPresenter>();
        using var reading = services.GetRequiredService<NativeReadingPresenter>();
        using var association = services.GetRequiredService<NativeWordAssociationPresenter>();
        using var scene = services.GetRequiredService<NativeScenePresenter>();
        using var conversation = services.GetRequiredService<NativeConversationPresenter>();
        using var video = services.GetRequiredService<NativeVideoWatchingPresenter>();
        Assert.NotNull(services.GetRequiredService<NativeResourceChooser>());
        Assert.NotNull(services.GetRequiredService<NativeClozeSentenceSource>());
    }

    [Fact]
    public async Task Matching_reads_the_device_words_and_each_pair_check_queues_an_answer()
    {
        await SeedAsync("w1", "w2", "w3", "w4");
        using var scope = _provider.CreateScope();
        using var matching = scope.ServiceProvider.GetRequiredService<NativeMatchingPresenter>();
        matching.CheckDelay = TimeSpan.Zero;

        var state = await matching.OpenAsync(await PlanLaunchAsync(NativeActivityCatalog.VocabularyMatching));

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(10, state.Tiles.Length);
        var target = state.Tiles.First(tile => tile.IsTarget);
        await matching.TapAsync(target.Id);
        var native = state.Tiles.First(tile => !tile.IsTarget && tile.WordId == target.WordId);
        await matching.TapAsync(native.Id);

        var attempts = (await _db.OutboxAsync(Owner)).Where(q => q.Kind == SyncChangeKinds.VocabularyAttempt).ToList();
        var attempt = Assert.Single(attempts);
        var answer = JsonSerializer.Deserialize<SyncVocabularyAttempt>(attempt.Data, Web)!;
        Assert.Equal((target.WordId, "VocabularyMatching", true), (answer.VocabularyWordId, answer.Activity, answer.WasCorrect));
        await matching.ExitAsync();
    }

    /// <summary>
    /// Translate's "Save to words" on the device build (issues 893 and 908): graded and saved through
    /// the presenter and <c>DeviceExampleSentenceStore</c> on a real device database, one sentence on
    /// each of the learner's own words (not the AI-only one), never twice, each queued as a row change.
    /// </summary>
    [Fact]
    public async Task Translation_save_to_words_writes_one_owned_sentence_per_word_and_queues_each()
    {
        string[] owned = [$"target-{Owner}-0", $"target-{Owner}-1"];
        await _db.SeedLearnerAsync(Owner, "LearnerLed", owned);
        await _db.ExecAsync(Owner,
            """
            INSERT INTO "SkillProfile" ("Id", "Title", "Description", "Language", "UserProfileId", "CreatedAt", "UpdatedAt")
            VALUES ('skill-1', 'Wants', 'Expressing wants', 'Korean', @owner, @now, @now)
            """, ("@owner", Owner), ("@now", DateTime.UtcNow));
        using var scope = _provider.CreateScope();
        // Only this test swaps the AI; the others keep the head's own registration.
        using var translation = ActivatorUtilities.CreateInstance<NativeTranslationPresenter>(
            scope.ServiceProvider, _translationAi);
        await translation.OpenAsync(new NativeActivityLaunch(NativeActivityCatalog.Translation, Owner, Today, null,
            [Resource], "skill-1", [], false, Resource, PlanActivityType.Translation));
        await translation.StartAsync();
        translation.SetInput("가고 싶어요");
        var state = await translation.GradeAsync();
        Assert.True(state.CanSaveToWords);
        Assert.Equal(2, state.SaveableWordCount);

        state = await translation.SaveToWordsAsync();
        Assert.True(state.IsSavedToWords, $"{state.Save} {state.Notice?.Key}");
        // Another tap and another grade of the same sentence add nothing.
        await translation.SaveToWordsAsync();
        translation.SetInput("가고 싶어요");
        await translation.GradeAsync();
        Assert.True((await translation.SaveToWordsAsync()).IsSavedToWords);

        var saved = await _db.QueryAsync(Owner,
            "SELECT \"Id\", \"VocabularyWordId\", \"UserProfileId\", \"TargetSentence\", \"NativeSentence\" FROM \"ExampleSentence\"",
            r => (Id: r.Str("Id"), Word: r.Str("VocabularyWordId"), Owner: r.Str("UserProfileId"),
                Target: r.Str("TargetSentence"), Native: r.StrOrNull("NativeSentence")));
        Assert.Equal(owned.Order(), saved.Select(row => row.Word).Order());
        Assert.All(saved, row =>
        {
            Assert.Equal(Owner, row.Owner);
            Assert.Equal("가고 싶어요.", row.Target);
            Assert.Equal("I want sentence 0.", row.Native);
        });
        var queued = (await _db.OutboxAsync(Owner)).Where(q => q.Table == "ExampleSentence").ToList();
        Assert.All(queued, q => Assert.Equal(SyncChangeKinds.RowUpsert, q.Kind));
        Assert.Equal(saved.Select(row => row.Id).Order(), queued.Select(q => q.Row!).Order());
    }

    [Fact]
    public async Task Reading_looks_words_up_saves_one_and_records_the_visit_through_the_device_stores()
    {
        await SeedAsync();
        await _db.ExecAsync(Owner,
            """
            INSERT INTO "VocabularyWord" ("Id", "CreatedAt", "UpdatedAt", "TargetLanguageTerm", "NativeLanguageTerm", "Language", "UserProfileId")
            VALUES ('weather', @now, @now, '날씨가', 'weather', 'Korean', @owner);
            INSERT INTO "ResourceVocabularyMapping" ("Id", "ResourceId", "VocabularyWordId") VALUES ('m', @resource, 'weather');
            """, ("@now", DateTime.UtcNow), ("@owner", Owner), ("@resource", Resource));
        using var scope = _provider.CreateScope();
        using var reading = scope.ServiceProvider.GetRequiredService<NativeReadingPresenter>();

        var state = await reading.OpenAsync(await PlanLaunchAsync(NativeActivityCatalog.Reading));
        Assert.Equal(NativePhase.Ready, state.Phase);
        var tokens = state.Sentences.SelectMany(sentence => sentence.Tokens).ToList();

        // An owned word is found by term; no AI is asked.
        state = await reading.TapWordAsync(tokens.Single(token => token.IsVocabulary).Id);
        Assert.Equal(("날씨가", "weather"), (state.WordPanel!.Word, state.WordPanel.Definition));
        Assert.Equal(VocabularyStage.New, state.WordPanel.Stage);
        Assert.Equal(0, _translator.Calls);
        await reading.CloseWordPanelAsync();

        // Another word is translated, can be saved to the resource, and its lookups are recorded.
        await reading.NextSentenceAsync();
        await reading.NextSentenceAsync();
        state = await reading.TapWordAsync(tokens.Single(token => token.Text == "공원에").Id);
        Assert.Equal("park", state.WordPanel!.Definition);
        Assert.True(state.WordPanel.CanSave);
        state = await reading.SaveWordAsync();
        Assert.True(state.WordPanel!.IsInVocabulary);
        Assert.Equal(NativeReadingText.WordSaved, state.Notice?.Key);
        await reading.ExitAsync();

        var saved = Assert.Single(await _db.QueryAsync(Owner,
            "SELECT \"Id\", \"UserProfileId\", \"NativeLanguageTerm\", \"Language\" FROM \"VocabularyWord\" WHERE \"TargetLanguageTerm\" = '공원에'",
            r => (Id: r.Str("Id"), Owner: r.Str("UserProfileId"), Native: r.Str("NativeLanguageTerm"), Language: r.Str("Language"))));
        Assert.Equal((Owner, "park", "Korean"), (saved.Owner, saved.Native, saved.Language));
        Assert.Equal(1, (await _db.QueryAsync(Owner,
            "SELECT COUNT(*) FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = @r AND \"VocabularyWordId\" = @w",
            r => r.GetInt32(0), ("@r", Resource), ("@w", saved.Id))).Single());
        var inputs = await _db.QueryAsync(Owner, "SELECT \"Input\" FROM \"UserActivity\" ORDER BY \"CreatedAt\"", r => r.StrOrNull("Input"));
        Assert.Contains("Dictionary lookup: 공원에", inputs);
        Assert.Contains("Added vocabulary: 공원에", inputs);

        var queued = await _db.OutboxAsync(Owner);
        Assert.Contains(queued, q => q.Kind == SyncChangeKinds.VocabularyCreate && q.Row == saved.Id);
        Assert.Contains(queued, q => q.Kind == SyncChangeKinds.RowUpsert && q.Table == "VocabularyLookup");
        Assert.Contains(queued, q => q.Kind == SyncChangeKinds.HistoryAdd && q.Table == "UserActivity");
        Assert.Single(await _db.QueryAsync(Owner, "SELECT 1 FROM \"VocabularyLookup\"", r => 1));
    }

    [Fact]
    public async Task Video_chooser_and_presenter_read_the_owners_video_resources_from_the_device()
    {
        await SeedAsync();
        await _db.ExecAsync(Owner,
            "UPDATE \"LearningResource\" SET \"MediaType\" = 'Video', \"MediaUrl\" = 'https://youtu.be/dQw4w9WgXcQ'");
        await _db.ExecAsync(Owner,
            "INSERT INTO \"LearningResource\" (\"Id\", \"IsSmartResource\", \"CreatedAt\", \"UpdatedAt\", \"UserProfileId\", \"Title\", \"Language\", \"MediaType\", \"MediaUrl\") VALUES ('theirs', 0, @now, @now, @other, 'Theirs', 'Korean', 'Video', 'https://youtu.be/aaaaaaaaaaa')",
            ("@now", DateTime.UtcNow), ("@other", DeviceTestDatabase.OwnerB));
        using var scope = _provider.CreateScope();

        var choice = await scope.ServiceProvider.GetRequiredService<NativeResourceChooser>().ChooseAsync(Owner, NativeActivityCatalog.VideoWatching, []);
        var option = Assert.Single(choice!.Offered);
        Assert.Equal(Resource, option.ResourceId);

        using var video = scope.ServiceProvider.GetRequiredService<NativeVideoWatchingPresenter>();
        var state = await video.OpenAsync(await PlanLaunchAsync(NativeActivityCatalog.VideoWatching));
        Assert.Equal((NativePhase.Ready, "dQw4w9WgXcQ"), (state.Phase, state.VideoId));
        var foreign = await scope.ServiceProvider.GetRequiredService<NativeResourceChooser>().FromPickAsync(Owner, NativeActivityCatalog.VideoWatching, "theirs");
        Assert.Null(foreign);
        await video.ExitAsync();
    }

    [Fact]
    public async Task What_an_empty_activity_adds_is_saved_for_the_owner_and_opens_it()
    {
        await SeedAsync();
        using var scope = _provider.CreateScope();
        var services = scope.ServiceProvider;
        var source = services.GetRequiredService<SentenceStudio.Services.IActivityMaterialSource>();
        Assert.Equal("Korean", await source.TargetLanguageAsync(Owner, default));
        Assert.True(await source.HasWordsAsync(Owner, default));

        var adding = (await SentenceStudio.Services.MaterialAdding.OpenAsync(source, null!, null, Owner, NativeActivityCatalog.Reading, "English", key => key,
            Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance))!;
        adding.Written = "오늘은 날씨가 좋아요. 공원에 갔어요.";
        var made = Assert.Single((await adding.AddTextAsync())!);

        var launch = await services.GetRequiredService<NativeResourceChooser>().FromPickAsync(Owner, NativeActivityCatalog.Reading, made);
        Assert.Equal([made], launch!.ResourceIds.ToArray());
        // Nobody else gets it, and nothing is written for somebody who is not signed in.
        Assert.Null(await source.SaveAsync(DeviceTestDatabase.OwnerB, new() { Title = "theirs", Transcript = "안녕.", Language = "Korean" }, [], default));
    }

    [Fact]
    public async Task Word_association_high_scores_and_rounds_go_through_the_device_history()
    {
        await SeedAsync();
        using var scope = _provider.CreateScope();
        var scores = scope.ServiceProvider.GetRequiredService<NativeWordAssociationScores>();
        var now = DateTime.Now;

        Assert.Equal(AssociationBest.Ever, await scores.CheckHighScoreAsync(Owner, 5, now, default));
        Assert.True(await scores.SaveAsync(Owner, 5, 12, ["a", "b"], default));
        Assert.Equal(AssociationBest.None, await scores.CheckHighScoreAsync(Owner, 5, now, default));
        Assert.Equal(AssociationBest.Ever, await scores.CheckHighScoreAsync(Owner, 6, now, default));
        Assert.False(await scores.SaveAsync(string.Empty, 5, 12, ["a"], default));

        var queued = Assert.Single(await _db.OutboxAsync(Owner));
        Assert.Equal((SyncChangeKinds.HistoryAdd, "WordAssociationScore"), (queued.Kind, queued.Table));
    }

    [Fact]
    public async Task Scene_gallery_and_conversation_scenarios_come_from_the_device()
    {
        await SeedAsync();
        using var scope = _provider.CreateScope();
        var images = scope.ServiceProvider.GetRequiredService<INativeSceneImageStore>();

        var added = await images.AddUrlAsync(Owner, "https://example.invalid/park.jpg", default);
        Assert.Equal(Owner, added!.UserProfileId);
        Assert.Equal([added.Id], (await images.ListAsync(Owner, default)).Select(i => i.Id));
        Assert.Equal(1, await images.DeleteAsync(Owner, [added.Id], default));
        Assert.Empty(await images.ListAsync(Owner, default));

        var scenarios = await scope.ServiceProvider.GetRequiredService<INativeConversationScenarios>().GetAllAsync(Owner, default);
        Assert.Contains(scenarios, s => s.Name == "First Meeting" && s.IsPredefined);
    }

    /// <summary>
    /// Conversation on the device build: each message lands in the device database and the outbox
    /// as it is sent and received, the history reads it back, and a delete is queued for the server.
    /// </summary>
    [Fact]
    public async Task Conversation_saves_messages_on_the_device_and_queues_them_and_its_delete()
    {
        await SeedAsync();
        using var scope = _provider.CreateScope();
        using var conversation = ActivatorUtilities.CreateInstance<NativeConversationPresenter>(
            scope.ServiceProvider, (INativeConversationAi)new EchoConversationAi());

        await conversation.OpenAsync(await PlanLaunchAsync(NativeActivityCatalog.Conversation));
        await conversation.Opening;
        Assert.Empty((await _db.OutboxAsync(Owner)).Where(q => q.Table is "Conversation" or "ConversationChunk"));
        conversation.SetDraft("안녕하세요");
        var sent = await conversation.SendAsync();
        Assert.Empty(sent.Notices);

        var rows = await _db.QueryAsync(Owner,
            "SELECT \"Text\", \"Comprehension\", \"UserProfileId\" FROM \"ConversationChunk\" ORDER BY \"SentTime\"",
            r => (Text: r.Str("Text"), Comprehension: r.Double("Comprehension"), Owner: r.Str("UserProfileId")));
        Assert.Equal([("opening", 0d, Owner), ("안녕하세요", 70d, Owner), ("echo 안녕하세요", 0d, Owner)], rows);
        var queued = (await _db.OutboxAsync(Owner)).Where(q => q.Table is "Conversation" or "ConversationChunk").ToList();
        // The conversation, the opening, the learner's message, then that message graded and the reply.
        Assert.Equal(["Conversation", "ConversationChunk", "ConversationChunk", "ConversationChunk", "ConversationChunk"],
            queued.Select(q => q.Table));
        Assert.All(queued, q => Assert.Equal(SyncChangeKinds.RowUpsert, q.Kind));

        var item = Assert.Single((await conversation.OpenHistoryAsync()).History!.Items);
        Assert.True(item.IsCurrent);
        var fresh = await conversation.DeleteHistoryAsync(item.Id);
        Assert.Equal(["opening"], fresh.Messages.Select(message => message.Text));
        Assert.Empty(await _db.QueryAsync(Owner, "SELECT 1 FROM \"ConversationChunk\"", r => 1));
        var removed = (await _db.OutboxAsync(Owner))[^1];
        Assert.Equal((SyncChangeKinds.RowDelete, "Conversation", item.Id), (removed.Kind, removed.Table, removed.Row));
        await conversation.ExitAsync();
    }

    private sealed class EchoConversationAi : INativeConversationAi
    {
        public Task<string?> StartAsync(string owner, ConversationScenario? scenario, string targetLanguage,
            CancellationToken cancellationToken) => Task.FromResult<string?>("opening");

        public Task<Reply?> ContinueAsync(string owner, IReadOnlyList<ConversationChunk> chunks,
            ConversationScenario? scenario, string targetLanguage, CancellationToken cancellationToken) =>
            Task.FromResult<Reply?>(new Reply { Message = "echo " + chunks[^1].Text, Comprehension = 70 });
    }

    private sealed class OutputLogger(Xunit.Abstractions.ITestOutputHelper output) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Sink(output, categoryName);

        public void Dispose()
        {
        }

        private sealed class Sink(Xunit.Abstractions.ITestOutputHelper output, string category) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                try
                {
                    output.WriteLine($"{logLevel} {category}: {formatter(state, exception)} {exception}");
                }
                catch (InvalidOperationException)
                {
                    // The test has finished.
                }
            }
        }
    }

    private sealed class Translator(string reply) : IOwnerBoundNativeAiGateway
    {
        public int Calls { get; private set; }

        public Task<T?> SendPromptAsync<T>(string owner, string prompt, CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult((T?)(object)reply);
        }
    }

    private sealed class Online : IConnectivityService
    {
        public bool IsInternetAvailable => true;
    }

    private sealed class Files(string path) : IFileSystemService
    {
        public string AppDataDirectory => path;

        public Task<Stream> OpenAppPackageFileAsync(string filename) => throw new NotSupportedException();
    }
}
