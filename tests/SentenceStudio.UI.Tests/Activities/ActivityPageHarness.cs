using System.Reflection;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Api;
using SentenceStudio.Services.Progress;
using SentenceStudio.Services.Timer;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
using Dispatcher = Microsoft.AspNetCore.Components.Dispatcher;

namespace SentenceStudio.UI.Tests.Activities;

/// <summary>
/// Hosts a real activity page against real repositories and services over scratch SQLite, with
/// a scripted AI gateway and a switchable active profile, so owner scoping and "no fake results"
/// regressions are checked on the page code the WebApp and MAUI heads both run.
/// </summary>
internal sealed class ActivityPageFixture : IAsyncDisposable
{
    public const string OwnerA = "activity-owner-a";
    public const string OwnerB = "activity-owner-b";

    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly string _appData = Path.Combine(Path.GetTempPath(), "ss-activity-tests-" + Guid.NewGuid().ToString("N"));

    public SwitchablePreferences Preferences { get; } = new() { ActiveId = OwnerA };
    public ScriptedAiGateway Ai { get; } = new();
    public List<ToastMessage> Toasts { get; } = new();
    public TestNavigationManager Navigation { get; } = new();
    public ServiceProvider Services { get; private set; } = null!;
    public ActivityTestRenderer Renderer { get; private set; } = null!;

    /// <param name="configure">Adds the services a page needs beyond the shared set.</param>
    public static async Task<ActivityPageFixture> CreateAsync(Action<IServiceCollection>? configure = null)
    {
        var fixture = new ActivityPageFixture();
        await fixture.InitializeAsync(configure);
        return fixture;
    }

    private async Task InitializeAsync(Action<IServiceCollection>? configure)
    {
        Directory.CreateDirectory(_appData);
        await _connection.OpenAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Settings:OpenAIKey"] = "fixture-only",
                ["AI:OpenAI:Endpoint"] = "https://localhost.invalid/openai/v1"
            })
            .Build();

        var toast = new ToastService();
        toast.OnShow += Toasts.Add;

        var services = new ServiceCollection();
        services.AddLogging(builder => builder.ClearProviders());
        services.AddHttpClient();
        services.AddDbContext<ApplicationDbContext>(options => options.UseSqlite(_connection));
        services.AddSingleton<IConfiguration>(configuration);
        services.AddSingleton<IPreferencesService>(Preferences);
        services.AddSingleton<IAiGatewayClient>(Ai);
        services.AddSingleton<IConnectivityService>(new OnlineConnectivity());
        services.AddSingleton<IFileSystemService>(new TemplateFiles(_appData));
        services.AddSingleton<ISyncService>(new NoOpSyncService());
        services.AddTieredChatClients(configuration, "fixture-only");
        services.AddSingleton<AiService>();
        services.AddSingleton<LearningResourceRepository>();
        services.AddSingleton<SentenceStudio.Data.Stores.ILearningResourceAppStore>(sp => sp.GetRequiredService<LearningResourceRepository>());
        services.AddSingleton<UserActivityRepository>();
        services.AddSingleton<UserProfileRepository>();
        services.AddSingleton<SkillProfileRepository>();
        services.AddSingleton<VocabularyProgressRepository>();
        services.AddSingleton<VocabularyLearningContextRepository>();
        services.AddSingleton<VocabularyProgressService>();
        services.AddSingleton<IVocabularyProgressService>(sp => sp.GetRequiredService<VocabularyProgressService>());
        services.AddSingleton<ProgressCacheService>();
        services.AddSingleton<WordAssociationService>();
        services.AddSingleton<TranslationService>();
        // Lookup history; it records only with a trusted user scope (see WithLearnerScope).
        services.AddSingleton<VocabularyLookupRepository>();
        services.AddSingleton<TeacherService>();
        services.AddSingleton<IActivityTimerService>(new ActivityTimerService());
        services.AddSingleton<IProgressService>(ThrowingStub<IProgressService>.Create());
        services.AddSingleton<IJSRuntime>(ThrowingStub<IJSRuntime>.Create());
        services.AddSingleton<IAudioPlayerFactory>(ThrowingStub<IAudioPlayerFactory>.Create());
        services.AddSingleton<SentenceStudio.Services.Api.ISpeechApiClient>(
            new SentenceStudio.Services.Api.SpeechApiClient(RefusingHandler.Client()));
        services.AddSingleton<SentenceStudio.Services.Api.ITimestampedSpeechApiClient>(
            new SentenceStudio.Services.Api.TimestampedSpeechApiClient(RefusingHandler.Client()));
        services.AddSingleton<ElevenLabsSpeechService>();
        services.AddSingleton(toast);
        // A test picks its language by setting the current UI culture first. Without one (CI's
        // Linux runner has no locale) it is English, as for a learner whose profile says "en";
        // otherwise the Study page's language switch leaves for the culture reload.
        var localize = new BlazorLocalizationService();
        if (System.Globalization.CultureInfo.CurrentUICulture.Equals(System.Globalization.CultureInfo.InvariantCulture))
            localize.SetCulture(new System.Globalization.CultureInfo("en"));
        services.AddSingleton(localize);
        services.AddScoped<SentenceStudio.WebUI.Services.CoachScreenSubject>();
        services.AddScoped<SentenceStudio.WebUI.Services.DisplayCultureApplier>();
        services.AddSingleton<NavigationManager>(Navigation);
        // A page that reads the quiz or voice preferences applies the learner's rows to them first.
        services.AddSingleton<SpeechVoicePreferences>();
        services.AddSingleton<VocabularyQuizPreferences>();
        services.AddSingleton<DeviceStudySettings>();
        services.AddScoped<LearnerDeviceSettings>();
        services.AddScoped<DeviceSyncNow>();
        // Which extra step was opened from Study and practiced, for the offer of a longer study time.
        services.AddSingleton<StudyTimeVisit>();
        services.AddScoped<SentenceStudio.Services.DailyReview.IDailyReviewLanguageHelp, DailyReviewLanguageHelp>();
        // Every page's header carries Sam's entry; with no overlay host attached it draws nothing.
        services.AddSingleton<SentenceStudio.WebUI.Shared.Sam.SamEntryState>();
        services.AddSingleton<CoachPersona>();
        // The mountain, and the account's card on Settings.
        services.AddSingleton<MountainBoard>();
        services.AddSingleton<IAppState, AppState>();
        services.AddSingleton<Microsoft.AspNetCore.Components.Authorization.AuthenticationStateProvider>(
            new SentenceStudio.UI.Tests.Coach.TestAuthenticationStateProvider());
        // The Study page: the learner's day and the Video Watching tile's videos.
        services.AddTransient<SentenceStudio.Services.Plans.IPlanDateContext>(_ =>
            new SentenceStudio.Services.Plans.PlanDateContext(TimeZoneInfo.Utc));
        // The store interfaces the pages inject, answered by the repositories above (as the web host does).
        SentenceStudio.Data.Stores.EfStoreRegistration.AddEfStores(services, ServiceLifetime.Singleton);
        services.AddActivityMaterial();
        configure?.Invoke(services);
        Services = services.BuildServiceProvider();

        await using (var scope = Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            await db.Database.EnsureCreatedAsync();
            db.UserProfiles.AddRange(
                new UserProfile { Id = OwnerA, Name = OwnerA, NativeLanguage = "English", TargetLanguage = "Korean", CreatedAt = DateTime.UtcNow },
                new UserProfile { Id = OwnerB, Name = OwnerB, NativeLanguage = "English", TargetLanguage = "Korean", CreatedAt = DateTime.UtcNow });
            await db.SaveChangesAsync();
        }

        Renderer = new ActivityTestRenderer(Services, Services.GetRequiredService<ILoggerFactory>());
    }

    /// <summary>
    /// The device user scope the web and MAUI heads register: the active learner is the
    /// switchable <c>active_profile_id</c> preference (used by <see cref="ActiveOwner"/>).
    /// </summary>
    public static void WithLearnerScope(IServiceCollection services)
    {
        services.AddSingleton<DeviceUserScopeProvider>();
        services.AddSingleton<SentenceStudio.Services.Plans.IUserScopeProvider>(sp =>
            sp.GetRequiredService<DeviceUserScopeProvider>());
    }

    /// <summary>Seeds a resource owned by <paramref name="owner"/> holding the given words.</summary>
    public async Task<(LearningResource Resource, List<VocabularyWord> Words)> SeedResourceAsync(
        string owner, params (string Target, string Native)[] words)
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var resource = new LearningResource
        {
            Id = Guid.NewGuid().ToString(),
            Title = "Fixture resource",
            MediaType = "Vocabulary List",
            Language = "Korean",
            UserProfileId = owner,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow,
        };
        db.LearningResources.Add(resource);
        var rows = new List<VocabularyWord>();
        foreach (var (target, native) in words)
        {
            var word = new VocabularyWord
            {
                Id = Guid.NewGuid().ToString(),
                TargetLanguageTerm = target,
                NativeLanguageTerm = native,
                Language = "Korean",
                LexicalUnitType = LexicalUnitType.Word,
                UserProfileId = owner,
                CreatedAt = DateTime.UtcNow,
                UpdatedAt = DateTime.UtcNow,
            };
            rows.Add(word);
            db.VocabularyWords.Add(word);
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                Id = Guid.NewGuid().ToString(), ResourceId = resource.Id, VocabularyWordId = word.Id
            });
        }
        await db.SaveChangesAsync();
        return (resource, rows);
    }

    public async Task<List<T>> RowsAsync<T>() where T : class
    {
        await using var scope = Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        return await db.Set<T>().AsNoTracking().ToListAsync();
    }

    public async ValueTask DisposeAsync()
    {
        Renderer.Dispose();
        await Services.DisposeAsync();
        await _connection.DisposeAsync();
        try { Directory.Delete(_appData, recursive: true); } catch (IOException) { }
    }
}

/// <summary>A renderer that hosts a page as a root component and can dispatch its events.</summary>
internal sealed class ActivityTestRenderer : Renderer
{
    public ActivityTestRenderer(IServiceProvider services, ILoggerFactory loggerFactory)
        : base(services, loggerFactory)
    {
    }

    public List<Exception> Unhandled { get; } = new();

    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

    protected override void HandleException(Exception exception) => Unhandled.Add(exception);

    /// <summary>The values the page wrote into fields that were on screen already, in order: in a browser each replaces what is there.</summary>
    public List<string?> WrittenValues { get; } = [];

    protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
    {
        for (var i = 0; i < renderBatch.UpdatedComponents.Count; i++)
            foreach (var edit in renderBatch.UpdatedComponents.Array[i].Edits)
                if (edit.Type == RenderTreeEditType.SetAttribute && renderBatch.ReferenceFrames.Array[edit.ReferenceFrameIndex] is { AttributeName: "value" } frame)
                    WrittenValues.Add(Convert.ToString(frame.AttributeValue));
        return Task.CompletedTask;
    }

    /// <summary>
    /// Types into the field with <c>id</c> <paramref name="elementId"/> as a browser does: it says what the field
    /// holds already, so the page writes a value back only when it wants another one there.
    /// </summary>
    public Task TypeIntoAsync(int componentId, string elementId, string text, string eventName = "oninput") =>
        Dispatcher.InvokeAsync(async () =>
        {
            var owner = OwnerOf(componentId, elementId) ?? throw new InvalidOperationException($"No element with id '{elementId}'.");
            await DispatchEventAsync(FindClickHandler(owner, "id", elementId, eventName)!.Value,
                new EventFieldInfo { ComponentId = owner, FieldValue = text }, new ChangeEventArgs { Value = text });
        });

    /// <summary>The component that draws an element itself, not through a child.</summary>
    private int? OwnerOf(int componentId, string elementId)
    {
        var frames = GetCurrentRenderTreeFrames(componentId);
        for (var i = 0; i < frames.Count; i++)
        {
            ref readonly var frame = ref frames.Array[i];
            if (frame.FrameType == RenderTreeFrameType.Attribute && frame.AttributeName == "id" && Convert.ToString(frame.AttributeValue) == elementId)
                return componentId;
            if (frame.FrameType == RenderTreeFrameType.Component && OwnerOf(frame.ComponentId, elementId) is { } nested)
                return nested;
        }
        return null;
    }

    public async Task<(int Id, TComponent Component)> RenderAsync<TComponent>(ParameterView parameters)
        where TComponent : IComponent
    {
        TComponent? instance = default;
        var id = await Dispatcher.InvokeAsync(async () =>
        {
            var component = InstantiateComponent(typeof(TComponent));
            instance = (TComponent)component;
            var componentId = AssignRootComponentId(component);
            await RenderRootComponentAsync(componentId, parameters);
            return componentId;
        });
        return (id, instance!);
    }

    public Task<(int Id, TComponent Component)> RenderAsync<TComponent>() where TComponent : IComponent =>
        RenderAsync<TComponent>(ParameterView.Empty);

    /// <summary>Leaves the page: takes it out and disposes it, as a navigation does.</summary>
    public Task RemoveAsync(int componentId) => Dispatcher.InvokeAsync(() => RemoveRootComponent(componentId));

    /// <summary>Invokes a private page method on the renderer's dispatcher, as an event handler would.</summary>
    public Task InvokeAsync(object component, string method, params object?[] args) =>
        Dispatcher.InvokeAsync(() =>
        {
            var info = component.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                ?? throw new InvalidOperationException($"Missing method {method}");
            return info.Invoke(component, args) as Task ?? Task.CompletedTask;
        });

    /// <summary>Clicks the element carrying <paramref name="attribute"/>=<paramref name="value"/>.</summary>
    public Task ClickElementAsync(int componentId, string attribute, string value) =>
        Dispatcher.InvokeAsync(async () =>
        {
            var handler = FindClickHandler(componentId, attribute, value)
                ?? throw new InvalidOperationException($"No clickable element with {attribute}='{value}'.");
            await DispatchEventAsync(handler, fieldInfo: null, new MouseEventArgs());
        });

    /// <summary>
    /// Changes the control with <c>id</c> <paramref name="elementId"/> the way the browser reports it:
    /// the value is a bool for a checkbox and the text for a radio, a select or a range.
    /// </summary>
    public Task ChangeElementAsync(int componentId, string elementId, object? value, string eventName = "onchange") =>
        Dispatcher.InvokeAsync(async () =>
        {
            var handler = FindClickHandler(componentId, "id", elementId, eventName)
                ?? throw new InvalidOperationException($"No element with id '{elementId}' and an {eventName} handler.");
            await DispatchEventAsync(handler, fieldInfo: null, new ChangeEventArgs { Value = value });
        });

    /// <summary>All text a component and its children rendered.</summary>
    public string RenderedText(int componentId)
    {
        var builder = new StringBuilder();
        CollectText(componentId, builder);
        return builder.ToString();
    }

    /// <summary>Everything a component and its children put on the page: text, markup and every attribute's value.</summary>
    public string Everything(int componentId)
    {
        var builder = new StringBuilder();
        CollectEverything(componentId, builder);
        return builder.ToString();
    }

    private void CollectEverything(int componentId, StringBuilder builder)
    {
        var frames = GetCurrentRenderTreeFrames(componentId);
        for (var i = 0; i < frames.Count; i++)
        {
            ref readonly var frame = ref frames.Array[i];
            if (frame.FrameType == RenderTreeFrameType.Component)
            {
                CollectEverything(frame.ComponentId, builder);
                // A child's own parameters are not on the page; what it draws from them is.
                while (i + 1 < frames.Count && frames.Array[i + 1].FrameType == RenderTreeFrameType.Attribute)
                    i++;
                continue;
            }
            builder.AppendLine(frame.FrameType switch
            {
                RenderTreeFrameType.Text => frame.TextContent,
                RenderTreeFrameType.Markup => frame.MarkupContent,
                RenderTreeFrameType.Attribute => Convert.ToString(frame.AttributeValue),
                _ => null,
            });
        }
    }

    private void CollectText(int componentId, StringBuilder builder)
    {
        var frames = GetCurrentRenderTreeFrames(componentId);
        for (var i = 0; i < frames.Count; i++)
        {
            ref readonly var frame = ref frames.Array[i];
            switch (frame.FrameType)
            {
                case RenderTreeFrameType.Text:
                    builder.Append(frame.TextContent).Append(' ');
                    break;
                case RenderTreeFrameType.Markup:
                    builder.Append(frame.MarkupContent).Append(' ');
                    break;
                case RenderTreeFrameType.Component:
                    CollectText(frame.ComponentId, builder);
                    break;
            }
        }
    }

    /// <summary>The first component under <paramref name="componentId"/> that <paramref name="match"/> accepts.</summary>
    public IComponent? FindComponent(int componentId, Func<IComponent, bool> match)
    {
        var frames = GetCurrentRenderTreeFrames(componentId);
        for (var i = 0; i < frames.Count; i++)
        {
            ref readonly var frame = ref frames.Array[i];
            if (frame.FrameType != RenderTreeFrameType.Component)
                continue;
            if (match(frame.Component))
                return frame.Component;
            var nested = FindComponent(frame.ComponentId, match);
            if (nested is not null)
                return nested;
        }
        return null;
    }

    /// <summary>
    /// The text inside each <paramref name="element"/> whose <paramref name="attribute"/> passes
    /// <paramref name="matches"/>, in the component and its children. An element with nothing
    /// computed in it is rendered as markup and is not found here: read <see cref="RenderedText"/> for it.
    /// </summary>
    public List<string> ElementTexts(int componentId, string element, string attribute, Func<string, bool> matches)
    {
        var texts = new List<string>();
        CollectElementTexts(componentId, element, attribute, matches, texts);
        return texts;
    }

    private void CollectElementTexts(int componentId, string element, string attribute,
        Func<string, bool> matches, List<string> texts)
    {
        var frames = GetCurrentRenderTreeFrames(componentId);
        for (var i = 0; i < frames.Count; i++)
        {
            ref readonly var frame = ref frames.Array[i];
            if (frame.FrameType == RenderTreeFrameType.Component)
            {
                CollectElementTexts(frame.ComponentId, element, attribute, matches, texts);
                continue;
            }
            if (frame.FrameType != RenderTreeFrameType.Element || frame.ElementName != element)
                continue;

            var end = i + frame.ElementSubtreeLength;
            var matched = false;
            // An element's own attributes come straight after it; a nested element's are not its.
            var ownAttributes = true;
            var text = new StringBuilder();
            for (var j = i + 1; j < end; j++)
            {
                ref readonly var inner = ref frames.Array[j];
                if (inner.FrameType != RenderTreeFrameType.Attribute)
                    ownAttributes = false;
                if (ownAttributes && inner.AttributeName == attribute
                    && matches(Convert.ToString(inner.AttributeValue) ?? string.Empty))
                    matched = true;
                else if (inner.FrameType == RenderTreeFrameType.Text)
                    text.Append(inner.TextContent);
            }
            if (matched)
                texts.Add(text.ToString().Trim());
        }
    }

    /// <summary>
    /// The rendered <paramref name="attribute"/> of the element whose <paramref name="identifiedBy"/>
    /// attribute is <paramref name="value"/>, in the component and its children. A bool attribute
    /// reads "True" when set. False when there is no such element; a null <paramref name="found"/>
    /// when the element does not carry the attribute.
    /// </summary>
    public bool TryGetAttribute(int componentId, string identifiedBy, string value, string attribute, out string? found)
    {
        found = null;
        var frames = GetCurrentRenderTreeFrames(componentId);
        for (var i = 0; i < frames.Count; i++)
        {
            ref readonly var frame = ref frames.Array[i];
            if (frame.FrameType == RenderTreeFrameType.Component)
            {
                if (TryGetAttribute(frame.ComponentId, identifiedBy, value, attribute, out found))
                    return true;
                continue;
            }
            if (frame.FrameType != RenderTreeFrameType.Element)
                continue;

            var matches = false;
            string? read = null;
            for (var j = i + 1; j < frames.Count && frames.Array[j].FrameType == RenderTreeFrameType.Attribute; j++)
            {
                ref readonly var attr = ref frames.Array[j];
                if (attr.AttributeName == identifiedBy && Convert.ToString(attr.AttributeValue) == value)
                    matches = true;
                if (attr.AttributeName == attribute)
                    read = Convert.ToString(attr.AttributeValue, System.Globalization.CultureInfo.InvariantCulture);
            }
            if (matches)
            {
                found = read;
                return true;
            }
        }
        return false;
    }

    private ulong? FindClickHandler(int componentId, string attribute, string value, string eventName = "onclick")
    {
        var frames = GetCurrentRenderTreeFrames(componentId);
        for (var i = 0; i < frames.Count; i++)
        {
            ref readonly var frame = ref frames.Array[i];
            if (frame.FrameType == RenderTreeFrameType.Component)
            {
                var nested = FindClickHandler(frame.ComponentId, attribute, value, eventName);
                if (nested is not null)
                    return nested;
                continue;
            }
            if (frame.FrameType != RenderTreeFrameType.Element)
                continue;

            var matches = false;
            ulong handler = 0;
            for (var j = i + 1; j < frames.Count && frames.Array[j].FrameType == RenderTreeFrameType.Attribute; j++)
            {
                ref readonly var attr = ref frames.Array[j];
                if (attr.AttributeName == attribute && Convert.ToString(attr.AttributeValue) == value)
                    matches = true;
                if (attr.AttributeName == eventName && attr.AttributeEventHandlerId != 0)
                    handler = attr.AttributeEventHandlerId;
            }
            if (matches && handler != 0)
                return handler;
        }
        return null;
    }
}

internal static class Members
{
    private const BindingFlags Flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

    public static T Get<T>(object component, string name)
    {
        var field = component.GetType().GetField(name, Flags);
        if (field is not null)
            return (T)field.GetValue(component)!;
        var property = component.GetType().GetProperty(name, Flags)
            ?? throw new InvalidOperationException($"Missing member {name}");
        return (T)property.GetValue(component)!;
    }

    public static void Set(object component, string name, object? value)
    {
        var field = component.GetType().GetField(name, Flags);
        if (field is not null)
        {
            field.SetValue(component, value);
            return;
        }
        var property = component.GetType().GetProperty(name, Flags)
            ?? throw new InvalidOperationException($"Missing member {name}");
        property.SetValue(component, value);
    }
}

internal sealed class SwitchablePreferences : IPreferencesService
{
    private readonly Dictionary<string, object?> _values = new(StringComparer.Ordinal);

    public string ActiveId { get; set; } = string.Empty;

    public T Get<T>(string key, T defaultValue)
    {
        if (key == "active_profile_id")
            return (T)(object)ActiveId;
        return _values.TryGetValue(key, out var value) && value is T typed ? typed : defaultValue;
    }

    public void Set<T>(string key, T value)
    {
        if (key != "active_profile_id")
            _values[key] = value;
    }

    public void Remove(string key) => _values.Remove(key);

    public void Clear() => _values.Clear();
}

/// <summary>
/// AI gateway whose answer each test scripts. <see cref="Hold"/> keeps the next calls in flight
/// until <see cref="Release"/>, so a test can act while a grade or lookup is pending.
/// </summary>
internal sealed class ScriptedAiGateway : IAiGatewayClient
{
    private TaskCompletionSource? _hold;
    private TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public List<string> Prompts { get; } = new();
    public Func<Type, object?> Respond { get; set; } = _ => null;

    /// <summary>Completes when a held call has reached the gateway.</summary>
    public Task Started => _started.Task;

    public void Hold()
    {
        _hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public void Release() => _hold?.TrySetResult();

    public async Task<T?> SendPromptAsync<T>(string prompt, AiTier tier = AiTier.Fast,
        string? reasoningEffort = null, CancellationToken cancellationToken = default)
    {
        lock (Prompts)
            Prompts.Add(prompt);
        if (_hold is { } hold)
        {
            _started.TrySetResult();
            await hold.Task;
        }
        return (T?)Respond(typeof(T));
    }

    /// <summary>Calls that sent system instructions separately from the messages (/api/v1/ai/chat-messages).</summary>
    public List<(string? Instructions, List<(string Role, string Content)> Messages)> MessageCalls { get; } = new();

    public async Task<T?> SendMessagesAsync<T>(List<(string role, string content)> messages,
        string? instructions = null, CancellationToken cancellationToken = default)
    {
        lock (MessageCalls)
            MessageCalls.Add((instructions, messages.Select(m => (m.role, m.content)).ToList()));
        if (_hold is { } hold)
        {
            _started.TrySetResult();
            await hold.Task;
        }
        return (T?)Respond(typeof(T));
    }

    public Task<string> AnalyzeImageAsync(string prompt, string imageBase64, string mediaType = "image/jpeg",
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException();
}

internal sealed class TestNavigationManager : NavigationManager
{
    public TestNavigationManager() => Initialize("http://localhost/", "http://localhost/");

    public List<string> Visited { get; } = new();

    protected override void NavigateToCore(string uri, bool forceLoad) => Visited.Add(uri);

    // NavigateTo(uri, replace: true) arrives here, as the vocabulary page's address sync does.
    protected override void NavigateToCore(string uri, NavigationOptions options) => Visited.Add(uri);
}

/// <summary>A stand-in for a service the tested path must never call.</summary>
public class ThrowingStub<T> : DispatchProxy where T : class
{
    public static T Create() => DispatchProxy.Create<T, ThrowingStub<T>>();

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        throw new NotSupportedException($"{typeof(T).Name}.{targetMethod?.Name} is not expected in this test.");
}

internal sealed class OnlineConnectivity : IConnectivityService
{
    public bool IsInternetAvailable => true;
}

/// <summary>Every prompt template renders the learner's input, which the gateway records.</summary>
internal sealed class TemplateFiles(string appData) : IFileSystemService
{
    public string AppDataDirectory => appData;

    public Task<Stream> OpenAppPackageFileAsync(string filename) =>
        Task.FromResult<Stream>(new MemoryStream(Encoding.UTF8.GetBytes(filename + ": {{ user_input }} / {{ context }}")));
}

/// <summary>Speech API requests fail as if the server were unreachable.</summary>
internal sealed class RefusingHandler : HttpMessageHandler
{
    public static HttpClient Client() => new(new RefusingHandler()) { BaseAddress = new Uri("https://api.invalid") };

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        throw new HttpRequestException("Speech service unreachable in this test.");
}
