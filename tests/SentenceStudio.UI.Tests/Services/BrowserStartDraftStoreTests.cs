using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;
using SentenceStudio.Services.Starting;
using SentenceStudio.Shared.Models;
using SentenceStudio.WebUI.Services;
#pragma warning disable BL0016

namespace SentenceStudio.UI.Tests.Services;

/// <summary>The start's draft on the web: in the visitor's browser, and there again after the page load of a sign-in.</summary>
public sealed class BrowserStartDraftStoreTests
{
    [Fact]
    public async Task The_draft_outlives_the_circuit_in_its_own_browser_and_no_other_has_it()
    {
        var (mine, another) = (new Browser("fr-FR"), new Browser("en-US"));
        var start = Start(mine);
        await start.LoadAsync();
        start.State.ExplainIn.Should().Be("French");
        await start.ChooseExplainInAsync("English");
        await start.StartAsync();
        await start.ToggleAsync("물");
        await start.FinishWordsAsync();

        // Signing in loads the whole page again: another circuit, the same browser.
        start = Start(mine);
        await start.LoadAsync();
        start.State.Step.Should().Be(StartStep.Account);
        start.State.Tapped.Should().Equal("물");

        start = Start(another);
        await start.LoadAsync();
        (start.State.Step, start.State.Tapped.Count).Should().Be((StartStep.Open, 0));
        mine.Stored.Keys.Should().Equal(StartDraft.StorageKey);
        another.Stored.Should().BeEmpty();
        await new BrowserStartDraftStore(mine, NullLogger<BrowserStartDraftStore>.Instance).RemoveAsync();
        mine.Stored.Should().BeEmpty();
    }

    [Fact]
    public async Task A_browser_that_refuses_its_storage_does_not_stop_the_start()
    {
        var start = Start(new Browser("fr-FR") { Refuses = true });
        await start.LoadAsync();
        await start.ChooseExplainInAsync("English");
        await start.StartAsync();
        await start.ToggleAsync("물");
        await start.FinishWordsAsync();

        start.State.Step.Should().Be(StartStep.Account);
        start.State.Tapped.Should().Equal("물");
    }

    private static StartPresenter Start(Browser browser)
    {
        var drafts = new BrowserStartDraftStore(browser, NullLogger<BrowserStartDraftStore>.Instance);
        return new(drafts, new NoStore(), new ServerStartConfirmation(), new NoStore(), key => key, () => drafts.Language,
            NullLogger<StartPresenter>.Instance, (learning, explainIn) => StartWords.For(learning, explainIn, true));
    }

    private sealed class NoStore : IStartStore, IStarterWordWriter
    {
        public Task<IReadOnlySet<int>> AddedLevelsAsync(string owner, string language, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlySet<int>>(new HashSet<int>());

        public Task<StartAccount?> LookAsync(string owner, IReadOnlyCollection<string> ids, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Nothing reads or writes a database before there is an account.");

        public Task SaveAsync(StartSave save, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Nothing reads or writes a database before there is an account.");

        public Task<IReadOnlyList<VocabularyWord>> WriteAsync(string owner, string native, string target, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("Nothing reads or writes a database before there is an account.");
    }

    private sealed class Browser(string language) : IJSRuntime, IJSObjectReference
    {
        public Dictionary<string, string> Stored { get; } = [];
        public bool Refuses { get; init; }

        public ValueTask<T> InvokeAsync<T>(string identifier, object?[]? args) => InvokeAsync<T>(identifier, default, args);

        public ValueTask<T> InvokeAsync<T>(string identifier, CancellationToken cancellationToken, object?[]? args)
        {
            object? answer = null;
            if (Refuses && identifier.StartsWith("localStorage", StringComparison.Ordinal))
                throw new JSException("The operation is insecure.");
            switch (identifier)
            {
                case "import": answer = this; break;
                case "browserLanguage": answer = language; break;
                case "localStorage.getItem": answer = Stored.GetValueOrDefault((string)args![0]!); break;
                case "localStorage.setItem": Stored[(string)args![0]!] = (string)args[1]!; break;
                case "localStorage.removeItem": Stored.Remove((string)args![0]!); break;
                default: throw new InvalidOperationException(identifier);
            }
            return ValueTask.FromResult((T)answer!);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
#pragma warning restore BL0016
