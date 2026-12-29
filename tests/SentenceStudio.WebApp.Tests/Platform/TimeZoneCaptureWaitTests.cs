using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using SentenceStudio.Contracts;
using SentenceStudio.Data;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebApp.Components;
using SentenceStudio.WebApp.Platform;
using SentenceStudio.WebUI.Services;

namespace SentenceStudio.WebApp.Tests.Platform;

/// <summary>
/// The pages inside <see cref="TimeZoneCapture"/> wait, on a learner's first visit only, for the
/// browser's time zone: Study would otherwise make its plan for the UTC day.
/// </summary>
public sealed class TimeZoneCaptureWaitTests
{
    private const string Learner = "first-visit";

    [Fact]
    public async Task AFirstVisit_KeepsThePagesBack_UntilTheZoneIsStored()
    {
        await using var host = await Host.CreateAsync(zone: null);

        var id = await host.OpenAsync();
        host.PageShown(id).Should().BeFalse("the learner's day is not known yet");

        host.Browser.Answer.SetResult("America/Chicago");
        await host.UntilShownAsync(id);

        (await host.ZoneAsync()).Should().Be("America/Chicago");
    }

    [Theory]
    [InlineData("America/Chicago", Learner)]
    [InlineData(null, null)]
    public async Task ALearnerWhoseZoneIsKnown_AndAVisitorWithNoLearner_NeverWait(string? zone, string? signedIn)
    {
        await using var host = await Host.CreateAsync(zone, signedIn);

        var id = await host.OpenAsync();

        host.PageShown(id).Should().BeTrue("the browser has not answered, and is not waited for");
        host.WaitWasDrawn.Should().BeFalse("not even for one frame");
    }

    [Fact]
    public async Task ABrowserThatCannotSay_DoesNotKeepThePagesBack()
    {
        await using var host = await Host.CreateAsync(zone: null);
        var id = await host.OpenAsync();

        host.Browser.Answer.SetException(new JSException("no Intl"));

        await host.UntilShownAsync(id);
        (await host.ZoneAsync()).Should().BeNull();
    }

    private sealed class Host : IAsyncDisposable
    {
        private readonly SqliteConnection _connection = new("Data Source=:memory:");
        private ServiceProvider _services = null!;
        private TestRenderer _renderer = null!;

        public Browser Browser { get; } = new();
        public bool WaitWasDrawn => _renderer.WaitWasDrawn;

        public static async Task<Host> CreateAsync(string? zone, string? signedIn = Learner)
        {
            var host = new Host();
            await host._connection.OpenAsync();
            host._services = new ServiceCollection()
                .AddLogging()
                .AddDbContext<ApplicationDbContext>(options => options.UseSqlite(host._connection))
                .AddSingleton<IJSRuntime>(host.Browser)
                .AddSingleton<AuthenticationStateProvider>(new SignedIn(signedIn))
                .AddScoped<BlazorLocalizationService>()
                .AddScoped<TimeZoneCaptureService>()
                .BuildServiceProvider();
            using (var scope = host._services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
                await db.Database.EnsureCreatedAsync();
                db.UserProfiles.Add(new UserProfile { Id = Learner, Name = "First visit", IanaTimeZoneId = zone, CreatedAt = DateTime.UtcNow });
                await db.SaveChangesAsync();
            }
            host._renderer = new TestRenderer(host._services);
            return host;
        }

        public Task<int> OpenAsync() => _renderer.OpenAsync();

        public bool PageShown(int id) => _renderer.Text(id).Contains("today's plan", StringComparison.Ordinal);

        public async Task UntilShownAsync(int id)
        {
            for (var i = 0; i < 200 && !PageShown(id); i++)
                await Task.Delay(20);
            PageShown(id).Should().BeTrue();
        }

        public async Task<string?> ZoneAsync()
        {
            using var scope = _services.CreateScope();
            return (await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().UserProfiles.AsNoTracking().SingleAsync()).IanaTimeZoneId;
        }

        public async ValueTask DisposeAsync()
        {
            await _renderer.DisposeAsync();
            await _services.DisposeAsync();
            await _connection.DisposeAsync();
        }
    }

    private sealed class SignedIn(string? profile) : AuthenticationStateProvider
    {
        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(new ClaimsPrincipal(
            profile is null ? new ClaimsIdentity() : new ClaimsIdentity([new Claim(AuthClaimTypes.UserProfileId, profile)], "test"))));
    }

    /// <summary>A browser that says its time zone when the test lets it.</summary>
    private sealed class Browser : IJSRuntime
    {
        public TaskCompletionSource<string> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => (TValue)(object)await Answer.Task;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
            InvokeAsync<TValue>(identifier, args);
    }

    private sealed class TestRenderer(IServiceProvider services) : Renderer(services, NullLoggerFactory.Instance)
    {
        public bool WaitWasDrawn { get; private set; }

        public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

        public Task<int> OpenAsync() => Dispatcher.InvokeAsync(async () =>
        {
            var id = AssignRootComponentId(InstantiateComponent(typeof(TimeZoneCapture)));
            RenderFragment page = builder => builder.AddContent(0, "today's plan");
            // Not awaited to quiet: the component waits for the browser, which the test answers later.
            _ = RenderRootComponentAsync(id, ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(TimeZoneCapture.ChildContent)] = page }));
            await Task.Yield();
            return id;
        });

        public string Text(int id)
        {
            var text = new StringBuilder();
            var frames = GetCurrentRenderTreeFrames(id);
            for (var i = 0; i < frames.Count; i++)
                text.Append(frames.Array[i].FrameType == RenderTreeFrameType.Text ? frames.Array[i].TextContent : string.Empty);
            return text.ToString();
        }

        protected override void HandleException(Exception exception) => throw exception;

        protected override Task UpdateDisplayAsync(in RenderBatch renderBatch)
        {
            for (var i = 0; i < renderBatch.ReferenceFrames.Count; i++)
                WaitWasDrawn |= renderBatch.ReferenceFrames.Array[i].FrameType == RenderTreeFrameType.Attribute
                    && renderBatch.ReferenceFrames.Array[i].AttributeValue as string == "time-zone-wait";
            return Task.CompletedTask;
        }
    }
}
