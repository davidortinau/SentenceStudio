using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using SentenceStudio.Contracts.Coach;
using SentenceStudio.Services.Api;
using SentenceStudio.WebUI.Services;
using SentenceStudio.WebUI.Shared;
using SentenceStudio.WebUI.Shared.Sam;

namespace SentenceStudio.UI.Tests.Coach;

/// <summary>
/// A circuit that disconnects while a component is importing or calling its script module is
/// normal, not a fault: the failure must not reach the renderer (which would end the circuit's
/// error handling with an unhandled exception). Any other failure still surfaces.
/// </summary>
public sealed class JsDisconnectGuardTests
{
    private static readonly JSDisconnectedException Disconnected = new("Circuit disconnected");

    private sealed class Harness : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;

        public Harness()
        {
            var services = new ServiceCollection();
            services.AddLogging();
            services.AddSingleton(Js);
            services.AddSingleton<IJSRuntime>(Js);
            services.AddSingleton<ICoachApiClient>(new FakeCoachApiClient
            {
                DurableHistoryAvailable = true,
                Availability = new CoachAvailabilityResponse
                {
                    IsAvailable = true,
                    State = CoachAvailabilityState.Available,
                    CanEditPlan = true,
                    IsDurableHistoryAvailable = true,
                    IsSamOverlayAvailable = true
                }
            });
            services.AddScoped<BlazorLocalizationService>();
            services.AddScoped<CoachPersona>();
            services.AddScoped<NavigationManager, TestNavigationManager>();
            services.AddScoped<AuthenticationStateProvider, TestAuthenticationStateProvider>();
            services.AddScoped<CoachFeatureFlags>();
            services.AddScoped<CoachConversationDirectory>();
            services.AddScoped<CoachMemoryDirectory>();
            services.AddScoped<CoachWorkspaceState>();
            services.AddScoped<CoachAccountBoundary>();
            services.AddScoped<SamEntryState>();
            _provider = services.BuildServiceProvider();
            ((TestAuthenticationStateProvider)_provider.GetRequiredService<AuthenticationStateProvider>())
                .SignIn("profile-a", "a@example.test");
            Renderer = new InteractiveTestRenderer(
                _provider, _provider.GetRequiredService<ILoggerFactory>());
        }

        public ScriptedJsRuntime Js { get; } = new();

        public InteractiveTestRenderer Renderer { get; }

        public async ValueTask DisposeAsync()
        {
            Renderer.Dispose();
            await _provider.DisposeAsync();
        }

        public async Task<int> RenderDialogAsync(bool visible)
        {
            var id = await Renderer.RenderAsync<CoachDialog>(ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(CoachDialog.Id)] = "dlg",
                    [nameof(CoachDialog.LabelledBy)] = "dlg-title",
                    [nameof(CoachDialog.IsVisible)] = visible
                }));
            await Renderer.Dispatcher.InvokeAsync(() => Task.CompletedTask);
            return id;
        }

        public async Task RenderSamOverlayAsync()
        {
            await Renderer.RenderAsync<SamOverlayHost>();
            await Renderer.Dispatcher.InvokeAsync(() => Task.CompletedTask);
        }
    }

    // The renderer reports a failed after-render task wrapped in an AggregateException.
    private static void AssertSurfacedAsJsException(InteractiveTestRenderer renderer)
    {
        var failure = renderer.Unhandled.Should().ContainSingle().Subject;
        var causes = failure is AggregateException all
            ? all.Flatten().InnerExceptions.ToArray()
            : [failure];
        causes.Should().ContainSingle(e => e is JSException);
    }

    // ---------------------------------------------------------------- CoachDialog

    [Fact]
    public async Task CoachDialog_ModuleImportDisconnects_DoesNotFaultTheRenderer()
    {
        await using var harness = new Harness();
        harness.Js.Failures["import"] = Disconnected;

        await harness.RenderDialogAsync(visible: true);

        harness.Renderer.Unhandled.Should().BeEmpty();
        harness.Js.Calls.Should().NotContain("openCoachModal", "there is no module to open it with");
    }

    [Theory]
    [InlineData(true, "openCoachModal")]
    [InlineData(false, "closeCoachModal")]
    public async Task CoachDialog_OpenOrCloseDisconnects_DoesNotFaultTheRenderer(bool visible, string call)
    {
        await using var harness = new Harness();
        harness.Js.Failures[call] = Disconnected;

        // A hidden dialog's first render has nothing to close; show then hide it to reach "close".
        var id = await harness.RenderDialogAsync(visible: true);
        if (!visible)
        {
            harness.Renderer.Unhandled.Should().BeEmpty();
            harness.Js.Failures.Clear();
            harness.Js.Failures[call] = Disconnected;
            await harness.Renderer.SetRootParametersAsync(id, ParameterView.FromDictionary(
                new Dictionary<string, object?>
                {
                    [nameof(CoachDialog.Id)] = "dlg",
                    [nameof(CoachDialog.LabelledBy)] = "dlg-title",
                    [nameof(CoachDialog.IsVisible)] = false
                }));
        }

        harness.Js.Calls.Should().Contain(call);
        harness.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task CoachDialog_ScriptRejectsTheOpen_StillSurfaces()
    {
        await using var harness = new Harness();
        harness.Js.Failures["openCoachModal"] = new JSException("bootstrap missing");

        await harness.RenderDialogAsync(visible: true);

        AssertSurfacedAsJsException(harness.Renderer);
    }

    // ---------------------------------------------------------------- Sam overlay

    [Theory]
    [InlineData("import")]
    [InlineData("initSamOverlay")]
    public async Task SamOverlayHost_FirstRenderDisconnects_DoesNotFaultTheRenderer(string failingCall)
    {
        await using var harness = new Harness();
        harness.Js.Failures[failingCall] = Disconnected;

        await harness.RenderSamOverlayAsync();

        harness.Js.Calls.Should().Contain(failingCall);
        harness.Renderer.Unhandled.Should().BeEmpty();
    }

    [Fact]
    public async Task SamOverlayHost_ScriptRejectsTheSetup_StillSurfaces()
    {
        await using var harness = new Harness();
        harness.Js.Failures["initSamOverlay"] = new JSException("overlay script threw");

        await harness.RenderSamOverlayAsync();

        AssertSurfacedAsJsException(harness.Renderer);
    }
}
