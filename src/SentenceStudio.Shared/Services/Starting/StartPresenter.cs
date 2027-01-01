using Microsoft.Extensions.Logging;
using SentenceStudio.Contracts.Profiles;

namespace SentenceStudio.Services.Starting;

public enum StartStep
{
    /// <summary>Nothing is known yet.</summary>
    Loading,

    /// <summary>The two languages.</summary>
    Open,

    /// <summary>The words to tap.</summary>
    Words,

    /// <summary>Sign in or create an account. There is no way past it into the app.</summary>
    Account,

    /// <summary>Signed in; what the account holds is being read. Without a connection it stays here with <see cref="StartProblem.Offline"/>.</summary>
    Checking,

    /// <summary>"Add these 12 words to your mountain?"</summary>
    Question,

    Saving,

    /// <summary>Show Study.</summary>
    Done,
}

public enum StartProblem
{
    None,

    /// <summary>The account could not be read: offer <see cref="StartPresenter.RetryAsync"/>.</summary>
    Offline,

    /// <summary>Nothing was saved and the draft is kept: offer <see cref="StartPresenter.RetryAsync"/>.</summary>
    NotSaved,

    /// <summary>
    /// The account is set up but the AI wrote no starter words: offer <see cref="StartPresenter.RetryAsync"/> and
    /// <see cref="StartPresenter.ContinueWithoutWordsAsync"/>.
    /// </summary>
    NoStarterWords,
}

/// <param name="Words">The words to tap, or null when this language has no such screen.</param>
/// <param name="Tapped">How many of them are tapped, in the order of tapping.</param>
public sealed record StartState(
    StartStep Step, string Learning, string ExplainIn, StartWordList? Words, IReadOnlyList<string> Tapped,
    bool SignedIn = false, bool CanGoBack = false, StartProblem Problem = StartProblem.None)
{
    public bool IsTapped(string term) => Tapped.Contains(term);
}

/// <summary>
/// The start, for every client (docs/moeum.md, "Milestone 7"): two languages, the words already met, an account, Study.
/// A client draws <see cref="State"/>, calls what was tapped, tells it who is signed in, and shows Study at
/// <see cref="StartStep.Done"/>. It can be closed at any step and comes back there.
/// </summary>
public sealed class StartPresenter(
    IStartDraftStore drafts, IStartStore store, IStartConfirmation confirmation, IStarterWordWriter starter,
    Func<string, string> text, Func<string?> deviceCulture, ILogger<StartPresenter> logger,
    Func<string, string, StartWordList?>? words = null)
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Func<string, string, StartWordList?> _words = words ?? StartWords.For;
    private StartDraft? _draft;
    private (string Id, string? Email)? _owner;
    private bool _languagesFromAccount;

    public StartState State { get; private set; } = new(StartStep.Loading, "Korean", "English", null, []);

    public event Action? Changed;

    /// <summary>Nobody is signed in: the first screen, or the one the app was closed at. Also after a sign-out.</summary>
    public Task LoadAsync(CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        _owner = null;
        _languagesFromAccount = false;
        _draft = await ReadDraftAsync(cancellationToken);
        Show(!Draft.LanguagesChosen ? StartStep.Open
            : !Draft.WordsDone && List is not null ? StartStep.Words : StartStep.Account);
    }, cancellationToken);

    /// <summary>Someone is signed in. Call it at every launch and after every sign-in, before Study is shown.</summary>
    /// <param name="confirmed">The account's content was confirmed for this sign-in already; otherwise it is asked for.</param>
    public Task EnterAsync(string owner, string? email, bool confirmed = false, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        return RunAsync(async () =>
        {
            _owner = (owner, email);
            _languagesFromAccount = false;
            _draft = await ReadDraftAsync(cancellationToken);
            await DecideAsync(confirmed, cancellationToken);
        }, cancellationToken);
    }

    public Task ChooseLearningAsync(string language, CancellationToken cancellationToken = default) =>
        ChooseAsync(language, LearnerProfileOptions.TargetLanguages, draft => draft with
        {
            Learning = language,
            // The language they had before takes the other place: a language is not explained in itself.
            ExplainIn = draft.ExplainIn == language ? draft.Learning : draft.ExplainIn,
        }, cancellationToken);

    public Task ChooseExplainInAsync(string language, CancellationToken cancellationToken = default) =>
        ChooseAsync(language, LearnerProfileOptions.Languages, draft => draft with
        {
            ExplainIn = language,
            Learning = draft.Learning == language ? draft.ExplainIn : draft.Learning,
        }, cancellationToken);

    /// <summary>"Start my mountain".</summary>
    public Task StartAsync(CancellationToken cancellationToken = default) => OnAsync(StartStep.Open, async () =>
    {
        await WriteDraftAsync(Draft with { LanguagesChosen = true, WordsDone = List is null }, cancellationToken);
        await AfterWordsAsync(cancellationToken);
    }, cancellationToken);

    /// <summary>"Sign in or create an account" on the first screen.</summary>
    public Task ShowAccountAsync(CancellationToken cancellationToken = default) => OnAsync(StartStep.Open, () =>
    {
        if (_owner is null)
            Show(StartStep.Account);
        return Task.CompletedTask;
    }, cancellationToken);

    public Task ToggleAsync(string term, CancellationToken cancellationToken = default) => OnAsync(StartStep.Words, async () =>
    {
        if (List?.Find(term) is null)
            return;
        await WriteDraftAsync(Draft with
        {
            Tapped = Draft.Tapped.Contains(term) ? Draft.Tapped.Where(tapped => tapped != term).ToArray() : [.. Draft.Tapped, term],
        }, cancellationToken);
        Show(StartStep.Words);
    }, cancellationToken);

    /// <summary>"That's enough", with words or with none.</summary>
    public Task FinishWordsAsync(CancellationToken cancellationToken = default) => OnAsync(StartStep.Words, async () =>
    {
        await WriteDraftAsync(Draft with { WordsDone = true }, cancellationToken);
        await AfterWordsAsync(cancellationToken);
    }, cancellationToken);

    /// <summary>"Skip this": what was tapped is dropped.</summary>
    public Task SkipWordsAsync(CancellationToken cancellationToken = default) => OnAsync(StartStep.Words, async () =>
    {
        await WriteDraftAsync(Draft with { Tapped = [], WordsDone = true }, cancellationToken);
        await AfterWordsAsync(cancellationToken);
    }, cancellationToken);

    /// <summary>One screen back, while <see cref="StartState.CanGoBack"/>. Nothing chosen is lost.</summary>
    public Task BackAsync(CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        if (!State.CanGoBack)
            return;
        if (State.Step == StartStep.Account && Draft.LanguagesChosen && List is not null)
        {
            await WriteDraftAsync(Draft with { WordsDone = false }, cancellationToken);
            Show(StartStep.Words);
            return;
        }
        if (Draft.LanguagesChosen)
            await WriteDraftAsync(Draft with { LanguagesChosen = false, WordsDone = false }, cancellationToken);
        Show(StartStep.Open);
    }, cancellationToken);

    /// <summary>
    /// An account is being created with this address. It may only be confirmed later, so the draft keeps
    /// whom it was for: another account is asked before it gets these words.
    /// </summary>
    public Task RegisteringAsync(string email, CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        if (_draft is not null && !string.IsNullOrWhiteSpace(email))
            await WriteDraftAsync(_draft.UsedWith(email), cancellationToken);
    }, cancellationToken);

    /// <summary>The answer to "Add these 12 words to your mountain?". It is asked once.</summary>
    public Task AnswerAsync(bool add, CancellationToken cancellationToken = default) => OnAsync(StartStep.Question, async () =>
    {
        if (add)
        {
            await WriteDraftAsync(Draft.UsedWith(AccountKey) with { LanguagesChosen = true, WordsDone = true }, cancellationToken);
            await SaveAsync(cancellationToken);
            return;
        }
        await RemoveDraftAsync(cancellationToken);
        await DecideAsync(true, cancellationToken);
    }, cancellationToken);

    /// <summary>Tries what failed again.</summary>
    public Task RetryAsync(CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        if (_owner is null || State.Problem == StartProblem.None)
            return;
        if (State.Step == StartStep.Saving)
            await SaveAsync(cancellationToken);
        else
            await DecideAsync(false, cancellationToken);
    }, cancellationToken);

    /// <summary>To Study without the starter words the AI could not write; Study offers them again.</summary>
    public Task ContinueWithoutWordsAsync(CancellationToken cancellationToken = default) => OnAsync(StartStep.Saving, async () =>
    {
        if (State.Problem != StartProblem.NoStarterWords)
            return;
        await TryAsync(StartProblem.NotSaved, async () =>
        {
            await store.SaveAsync(Saving(await LookAsync(cancellationToken), [], finished: true), cancellationToken);
            await RemoveDraftAsync(cancellationToken);
            Show(StartStep.Done);
        }, cancellationToken);
    }, cancellationToken);

    private StartDraft Draft => _draft ??= NewDraft();

    private StartWordList? List => _words(Draft.Learning, Draft.ExplainIn);

    /// <summary>The address when the client knows it, so an account confirmed later is the same one.</summary>
    private string AccountKey => string.IsNullOrWhiteSpace(_owner!.Value.Email) ? _owner.Value.Id : _owner.Value.Email;

    private StartDraft NewDraft()
    {
        var explainIn = StartDefaults.ExplainIn(deviceCulture());
        return StartDraft.New(StartDefaults.Learning(explainIn), explainIn);
    }

    private async Task DecideAsync(bool confirmed, CancellationToken cancellationToken)
    {
        Show(StartStep.Checking);
        await TryAsync(StartProblem.Offline, async () =>
        {
            var account = await LookAsync(cancellationToken);
            var tapped = StartContent.Tapped(Draft, List).Count > 0;
            // Most launches: the learner has words here and nothing to decide, so nothing waits for the network.
            if (!confirmed && (account.Words > 0 || account.Finished) && !tapped)
                confirmed = true;
            if (!confirmed && await confirmation.ConfirmAsync(_owner!.Value.Id, cancellationToken))
            {
                confirmed = true;
                account = await LookAsync(cancellationToken);
            }
            if (!confirmed)
            {
                // What is missing here may only not have arrived. What is here is enough to study with, and the
                // draft is settled when there is a connection.
                if (account.IsUntouched)
                    Show(StartStep.Checking, StartProblem.Offline);
                else
                    Show(StartStep.Done);
                return;
            }
            var anothers = Draft.IsAnothers(AccountKey);
            if (account.DraftSaved || (account.Words > 0 || account.Finished) && !tapped)
            {
                await RemoveDraftAsync(cancellationToken);
                Show(StartStep.Done);
            }
            else if (tapped && (account.Words > 0 || account.Finished || anothers))
                Show(StartStep.Question);
            else
            {
                if (anothers)
                    await RemoveDraftAsync(cancellationToken);
                await StartOfAccountAsync(account, cancellationToken);
            }
        }, cancellationToken);
    }

    /// <summary>An account without words: the first screen nobody has answered.</summary>
    private async Task StartOfAccountAsync(StartAccount account, CancellationToken cancellationToken)
    {
        if (!Draft.LanguagesChosen && !account.IsUntouched
            && LearnerProfileOptions.NormalizeLanguage(account.TargetLanguage) is { } learning
            && LearnerProfileOptions.TargetLanguages.Contains(learning)
            && LearnerProfileOptions.NormalizeLanguage(account.NativeLanguage) is { } explainIn
            && LearnerProfileOptions.Languages.Contains(explainIn))
        {
            _languagesFromAccount = true;
            _draft = Draft with { Learning = learning, ExplainIn = explainIn, LanguagesChosen = true, Tapped = [], WordsDone = false };
        }
        if (!Draft.LanguagesChosen)
            Show(StartStep.Open);
        else
            await AfterWordsAsync(cancellationToken, confirmed: true);
    }

    private async Task AfterWordsAsync(CancellationToken cancellationToken, bool confirmed = false)
    {
        if (!Draft.WordsDone && List is not null)
            Show(StartStep.Words);
        else if (_owner is null)
            Show(StartStep.Account);
        else
            await SaveAsync(cancellationToken, confirmed);
    }

    /// <param name="confirmed">The account was read a moment ago.</param>
    private async Task SaveAsync(CancellationToken cancellationToken, bool confirmed = false)
    {
        Show(StartStep.Saving);
        await TryAsync(StartProblem.NotSaved, async () =>
        {
            // Before the rows: if the app is closed between the two, whoever signs in next is asked.
            await WriteDraftAsync(Draft.UsedWith(AccountKey), cancellationToken);
            // Another device may have set the account up since it was looked at.
            if (!confirmed && !await confirmation.ConfirmAsync(_owner!.Value.Id, cancellationToken))
            {
                Show(StartStep.Checking, StartProblem.Offline);
                return;
            }
            var account = await LookAsync(cancellationToken);
            if (!account.DraftSaved)
            {
                var at = DateTime.UtcNow;
                var (owner, list) = (_owner!.Value.Id, List);
                IReadOnlyList<StartResource> resources;
                if (list is not null && StartContent.Tapped(Draft, list).Count > 0)
                    resources = StartContent.FromTapped(owner, Draft, list, text, at);
                else if (account.Words > 0)
                    resources = [];
                // The pack's meanings are English.
                else if (Draft.ExplainIn == "English" && StarterPack.ForLanguage(Draft.Learning) is { } pack)
                    resources = [StartContent.Starter(owner, Draft, pack, text, at)];
                else
                {
                    // The AI takes a while and may fail, so the account is set up first.
                    await store.SaveAsync(Saving(account, [], finished: false), cancellationToken);
                    if (await WriteStarterAsync(owner, cancellationToken) is not { Count: > 0 } written)
                    {
                        Show(StartStep.Saving, StartProblem.NoStarterWords);
                        return;
                    }
                    resources = [StartContent.Starter(owner, Draft, written, text, at)];
                }
                await store.SaveAsync(Saving(account, resources, finished: true), cancellationToken);
            }
            await RemoveDraftAsync(cancellationToken);
            Show(StartStep.Done);
        }, cancellationToken);
    }

    private StartSave Saving(StartAccount account, IReadOnlyList<StartResource> resources, bool finished)
    {
        var (owner, email) = _owner!.Value;
        var at = DateTime.UtcNow;
        return new(owner, email, Draft.Learning,
            account.Words > 0 || account.Finished ? null : new StartProfile(Draft.ExplainIn, Draft.Learning, StartDefaults.Level,
                account.IsUntouched ? new StartNewProfile(StartDefaults.NameFor(account.Name, email),
                    StartDefaults.DisplayLanguage(Draft.ExplainIn), StartDefaults.SessionMinutes) : null),
            StartContent.Skill(owner, Draft, text, at), resources, finished);
    }

    private async Task<IReadOnlyList<Shared.Models.VocabularyWord>> WriteStarterAsync(string owner, CancellationToken cancellationToken)
    {
        try
        {
            return await starter.WriteAsync(owner, Draft.ExplainIn, Draft.Learning, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The start has no starter words: the AI request failed.");
            return [];
        }
    }

    private async Task<StartAccount> LookAsync(CancellationToken cancellationToken) =>
        await store.LookAsync(_owner!.Value.Id, StartContent.ResourceIds(_owner.Value.Id, Draft, List), cancellationToken)
        ?? throw new InvalidOperationException("The start needs the signed-in owner.");

    private Task ChooseAsync(string language, IReadOnlyList<string> offered, Func<StartDraft, StartDraft> change,
        CancellationToken cancellationToken) => OnAsync(StartStep.Open, async () =>
        {
            if (!offered.Contains(language))
                return;
            var before = Draft;
            var after = change(before);
            if (after == before)
                return;
            // The tapped words were of the other list.
            await WriteDraftAsync(after with { Tapped = [], WordsDone = false }, cancellationToken);
            Show(StartStep.Open);
        }, cancellationToken);

    private void Show(StartStep step, StartProblem problem = StartProblem.None)
    {
        var list = List;
        State = new StartState(step, Draft.Learning, Draft.ExplainIn, list,
            StartContent.Tapped(Draft, list).Select(word => word.Term).ToArray(), _owner is not null,
            step == StartStep.Account || step == StartStep.Words && !_languagesFromAccount, problem);
        Changed?.Invoke();
    }

    /// <summary>One action after the other; an action of a screen that is no longer shown does nothing.</summary>
    private Task OnAsync(StartStep step, Func<Task> action, CancellationToken cancellationToken) =>
        RunAsync(() => State.Step == step ? action() : Task.CompletedTask, cancellationToken);

    private async Task RunAsync(Func<Task> action, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await action();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task TryAsync(StartProblem problem, Func<Task> action, CancellationToken cancellationToken)
    {
        try
        {
            await action();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogError(ex, "The start stopped at {Step} ({Problem}); the draft is kept.", State.Step, problem);
            Show(State.Step, problem);
        }
    }

    private async Task<StartDraft?> ReadDraftAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await drafts.ReadAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The start's draft could not be read.");
            return null;
        }
    }

    /// <summary>A draft that cannot be stored still works until the app is closed.</summary>
    private async Task WriteDraftAsync(StartDraft draft, CancellationToken cancellationToken)
    {
        _draft = draft;
        try
        {
            await drafts.WriteAsync(draft, cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The start's draft could not be stored.");
        }
    }

    /// <summary>One that stays is found saved at the next launch, and removed then.</summary>
    private async Task RemoveDraftAsync(CancellationToken cancellationToken)
    {
        _draft = null;
        try
        {
            await drafts.RemoveAsync(cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "The start's draft could not be removed.");
        }
    }
}
