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
/// <param name="Owner">Who is signed in.</param>
/// <param name="FollowsChoice">The app is shown in the language chosen here: there is no account yet, or a new one. Any other keeps its own.</param>
/// <param name="AsksLearning">False when the account has this language and lacks the other, the only thing to ask.</param>
/// <param name="AsksExplainIn">As <paramref name="AsksLearning"/>.</param>
/// <param name="Tapped">How many of them are tapped, in the order of tapping.</param>
/// <param name="Levels">The words by level to offer beside them, or null.</param>
/// <param name="Level">The words up to this level are taken; 0 for none.</param>
/// <param name="WordCount">Every word taken, tapped or by level.</param>
public sealed record StartState(
    StartStep Step, string Learning, string ExplainIn, StartWordList? Words, IReadOnlyList<string> Tapped,
    bool SignedIn = false, bool CanGoBack = false, StartProblem Problem = StartProblem.None,
    string? Owner = null, bool FollowsChoice = false, bool AsksLearning = true, bool AsksExplainIn = true,
    LevelWordList? Levels = null, int Level = 0, int WordCount = 0)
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
    private bool _registering;
    private (bool Learning, bool ExplainIn) _asks = (true, true);
    private bool _followsChoice = true;

    public StartState State { get; private set; } = new(StartStep.Loading, "Korean", "English", null, []);

    public event Action? Changed;

    /// <summary>Nobody is signed in: the first screen, or the one the app was closed at. Also after a sign-out.</summary>
    public Task LoadAsync(CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        _owner = null;
        _languagesFromAccount = false;
        _followsChoice = true;
        _asks = (true, true);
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
            _followsChoice = false;
            _asks = (true, true);
            _draft = await ReadDraftAsync(cancellationToken);
            await DecideAsync(confirmed, cancellationToken);
        }, cancellationToken);
    }

    public Task ChooseLearningAsync(string language, CancellationToken cancellationToken = default) =>
        !CanChoose(language, _asks.Learning, _asks.ExplainIn, Draft.ExplainIn) ? Task.CompletedTask
        : ChooseAsync(language, LearnerProfileOptions.TargetLanguages, draft => draft with
        {
            Learning = language,
            // The language they had before takes the other place: a language is not explained in itself.
            ExplainIn = draft.ExplainIn == language ? draft.Learning : draft.ExplainIn,
        }, cancellationToken);

    public Task ChooseExplainInAsync(string language, CancellationToken cancellationToken = default) =>
        !CanChoose(language, _asks.ExplainIn, _asks.Learning, Draft.Learning) ? Task.CompletedTask
        : ChooseAsync(language, LearnerProfileOptions.Languages, draft => draft with
        {
            ExplainIn = language,
            Learning = draft.Learning == language ? draft.ExplainIn : draft.Learning,
        }, cancellationToken);

    // A language the account has is not asked for, and the other cannot be the same.
    private static bool CanChoose(string language, bool asked, bool otherAsked, string other) => asked && (otherAsked || language != other);

    /// <summary>"Start my mountain".</summary>
    public Task StartAsync(CancellationToken cancellationToken = default) => OnAsync(StartStep.Open, async () =>
    {
        await WriteDraftAsync(Draft with { LanguagesChosen = true, WordsDone = List is null }, cancellationToken);
        if (_owner is not null && !_followsChoice)
            await DecideAsync(false, cancellationToken);
        else
            await NextAsync(cancellationToken);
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
            Agreed = _owner is not null,
            Tapped = Draft.Tapped.Contains(term) ? Draft.Tapped.Where(tapped => tapped != term).ToArray() : [.. Draft.Tapped, term],
        }, cancellationToken);
        Show(StartStep.Words);
    }, cancellationToken);

    /// <summary>The words up to a level, all at once; the same level again takes them back.</summary>
    public Task ChooseLevelAsync(int level, CancellationToken cancellationToken = default) => OnAsync(StartStep.Words, async () =>
    {
        if (level <= 0 || LevelWords.Valid(level, State.Levels) != level)
            return;
        await WriteDraftAsync(Draft with { Agreed = _owner is not null, Level = Draft.Level == level ? 0 : level }, cancellationToken);
        Show(StartStep.Words);
    }, cancellationToken);

    /// <summary>"That's enough", with words or with none.</summary>
    public Task FinishWordsAsync(CancellationToken cancellationToken = default) => OnAsync(StartStep.Words, async () =>
    {
        await WriteDraftAsync(Draft with { WordsDone = true }, cancellationToken);
        await NextAsync(cancellationToken);
    }, cancellationToken);

    /// <summary>"Skip this": what was tapped is dropped.</summary>
    public Task SkipWordsAsync(CancellationToken cancellationToken = default) => OnAsync(StartStep.Words, async () =>
    {
        await WriteDraftAsync(Draft with { Tapped = [], Level = 0, WordsDone = true }, cancellationToken);
        await NextAsync(cancellationToken);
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
        // One used with an address already stays that one's.
        if (_draft is { For: null } && !string.IsNullOrWhiteSpace(email))
        {
            await WriteDraftAsync(_draft.UsedWith(email), cancellationToken);
            _registering = true;
        }
    }, cancellationToken);

    /// <summary>The server refused that address, so the draft is still nobody's: the next address is the same person's.</summary>
    public Task NotRegisteredAsync(CancellationToken cancellationToken = default) => RunAsync(async () =>
    {
        if (_registering && _draft is not null && _owner is null)
            await WriteDraftAsync(_draft with { For = null }, cancellationToken);
        _registering = false;
    }, cancellationToken);

    /// <summary>The answer to "Add these 12 words to your mountain?". It is asked once.</summary>
    public Task AnswerAsync(bool add, CancellationToken cancellationToken = default) => OnAsync(StartStep.Question, async () =>
    {
        if (add)
        {
            await WriteDraftAsync(Draft with { LanguagesChosen = true, WordsDone = true, Agreed = true }, cancellationToken);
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
        confirmation.TryAgain();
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
            await store.SaveAsync(Saving(profile: false, [], finished: true), cancellationToken);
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
            // From here on it is this account's, also when it is closed or goes offline before anything is decided.
            if (Draft.For is null)
                await WriteDraftAsync(Draft, cancellationToken);
            var account = await LookAsync(cancellationToken);
            var anothers = Draft.IsAnothers(AccountKey);
            var tapped = StartContent.Count(Draft, List) > 0;
            // Most launches: a learner with nothing to decide, so nothing waits for the network.
            if (!tapped && !account.LacksLanguage && !IsSettingUp(account) && (account.Words > 0 || account.Finished || account.IsTouched && ListOf(account) is null))
                confirmed = true;
            if (!confirmed && await confirmation.ConfirmAsync(_owner!.Value.Id, cancellationToken))
            {
                confirmed = true;
                account = await LookAsync(cancellationToken);
            }
            var isNew = account.IsUntouched || IsSettingUp(account);
            _followsChoice = isNew;
            // An account's own languages are not chosen here, so there is no way back to them.
            _languagesFromAccount = !isNew;
            if (!confirmed)
            {
                // What is missing here may only not have arrived. What is here is enough to study with, and the
                // draft is settled when there is a connection.
                if (isNew || account.LacksLanguage)
                    Show(StartStep.Checking, StartProblem.Offline);
                else
                    Show(StartStep.Done);
                return;
            }
            if (!isNew && account.LacksLanguage && !(tapped && (anothers || IsConflicting(account))))
            {
                if (anothers)
                    await RemoveDraftAsync(cancellationToken);
                if (!Draft.LanguagesChosen || IsConflicting(account))
                {
                    AskLanguage(account);
                    return;
                }
                await store.SaveAsync(new(_owner!.Value.Id, _owner.Value.Email, Draft.Learning, null, null, [], Finished: false,
                    WithMissing(account)), cancellationToken);
                account = await LookAsync(cancellationToken);
                if (account.LacksLanguage)
                    throw new InvalidOperationException("The account still has no language after it was saved.");
                _asks = (true, true);
            }
            if (account.DraftSaved)
                await EndAsync(cancellationToken, account);
            else if (tapped && (anothers || !isNew && !Draft.Agreed))
                Show(StartStep.Question);
            else if (tapped || isNew && !anothers)
                await NextAsync(cancellationToken, confirmed: true);
            else if (isNew)
            {
                await RemoveDraftAsync(cancellationToken);
                Show(StartStep.Open);
            }
            else if (account.Words > 0 || account.Finished || ListOf(account) is null)
                await EndAsync(cancellationToken);
            else if (!anothers && Draft.WordsDone)
                await SaveAsync(cancellationToken, confirmed: true);
            else
            {
                await WriteDraftAsync(NewDraft() with
                {
                    Learning = LearnerProfileOptions.NormalizeLanguage(account.TargetLanguage)!,
                    ExplainIn = LearnerProfileOptions.NormalizeLanguage(account.NativeLanguage)!, LanguagesChosen = true,
                }, cancellationToken);
                Show(StartStep.Words);
            }
        }, cancellationToken);
    }

    /// <summary>The first screen with only the language an account lacks.</summary>
    private void AskLanguage(StartAccount account)
    {
        _asks = (string.IsNullOrWhiteSpace(account.TargetLanguage), string.IsNullOrWhiteSpace(account.NativeLanguage));
        // Only held here: a language the app does not list would make the stored draft unreadable.
        var both = WithMissing(account);
        _draft = Draft with { Learning = both.TargetLanguage, ExplainIn = both.NativeLanguage };
        Show(StartStep.Open);
    }

    /// <summary>
    /// The draft's language for the side the account lacks is the account's other one. Nobody chose another yet, so it is
    /// asked for; words that were tapped are saved first.
    /// </summary>
    private bool IsConflicting(StartAccount account) =>
        account.LacksLanguage && WithMissing(account) is var both
        && (string.IsNullOrWhiteSpace(account.TargetLanguage) && both.TargetLanguage != Draft.Learning
            || string.IsNullOrWhiteSpace(account.NativeLanguage) && both.NativeLanguage != Draft.ExplainIn);

    /// <summary>The account's own languages, and the draft's where it has none; never one language twice.</summary>
    private StartLanguages WithMissing(StartAccount account)
    {
        string? Own(string? language) => string.IsNullOrWhiteSpace(language) ? null : LearnerProfileOptions.NormalizeLanguage(language);
        var learning = Own(account.TargetLanguage);
        var explainIn = Own(account.NativeLanguage) ?? (Draft.ExplainIn != learning ? Draft.ExplainIn
            : LearnerProfileOptions.Languages.First(language => language != learning));
        return new(explainIn, learning ?? (Draft.Learning != explainIn ? Draft.Learning : StartDefaults.Learning(explainIn)));
    }

    /// <summary>The account only looks set up because this draft has begun to do it.</summary>
    private bool IsSettingUp(StartAccount account) =>
        Draft.SettingUp && !Draft.IsAnothers(AccountKey) && account.CanBeBeingSetUp;

    /// <summary>The words to tap in the languages an account has.</summary>
    private StartWordList? ListOf(StartAccount account) =>
        LearnerProfileOptions.NormalizeLanguage(account.TargetLanguage) is { } learning
        && LearnerProfileOptions.NormalizeLanguage(account.NativeLanguage) is { } explainIn ? _words(learning, explainIn) : null;

    /// <param name="account">When given, one that still lacks a language is asked for it first.</param>
    private async Task EndAsync(CancellationToken cancellationToken, StartAccount? account = null)
    {
        await RemoveDraftAsync(cancellationToken);
        if (account is { LacksLanguage: true })
            AskLanguage(account);
        else
            Show(StartStep.Done);
    }

    /// <summary>The first screen nobody has answered, or the save.</summary>
    private async Task NextAsync(CancellationToken cancellationToken, bool confirmed = false)
    {
        if (!Draft.LanguagesChosen)
            Show(StartStep.Open);
        else if (!Draft.WordsDone && List is not null)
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
            // Another device may have set the account up since it was looked at.
            if (!confirmed && !await confirmation.ConfirmAsync(_owner!.Value.Id, cancellationToken))
            {
                Show(StartStep.Checking, StartProblem.Offline);
                return;
            }
            StartAccount? account = await LookAsync(cancellationToken);
            if (!account.DraftSaved)
            {
                var at = DateTime.UtcNow;
                var (owner, list, isNew) = (_owner!.Value.Id, List, account.IsUntouched || IsSettingUp(account));
                if (account.IsUntouched)
                    await WriteDraftAsync(Draft with { SettingUp = true }, cancellationToken);
                IReadOnlyList<StartResource> resources;
                if (StartContent.Count(Draft, list) > 0)
                    resources = [
                        .. list is null ? [] : StartContent.FromTapped(owner, Draft, list, text, at),
                        .. LevelWords.For(Draft.Learning, Draft.ExplainIn) is { } levels && StartContent.Level(Draft) is > 0 and var level
                            ? LevelWords.Resources(owner, Draft.Id, levels, level,
                                await store.AddedLevelsAsync(owner, Draft.Learning, cancellationToken), text, at) : []];
                // Only a new account gets words it did not ask for.
                else if (!isNew)
                    resources = [];
                // The pack's meanings are English.
                else if (Draft.ExplainIn == "English" && StarterPack.ForLanguage(Draft.Learning) is { } pack)
                    resources = [StartContent.Starter(owner, Draft, pack, text, at)];
                else
                {
                    // The AI takes a while and may fail, so the account is set up first.
                    await store.SaveAsync(Saving(account.IsUntouched, [], finished: false, account), cancellationToken);
                    if (await WriteStarterAsync(owner, cancellationToken) is not { Count: > 0 } written)
                    {
                        Show(StartStep.Saving, StartProblem.NoStarterWords);
                        return;
                    }
                    resources = [StartContent.Starter(owner, Draft, written, text, at)];
                    await store.SaveAsync(Saving(profile: false, resources, finished: true), cancellationToken);
                    await EndAsync(cancellationToken);
                    return;
                }
                var save = Saving(account.IsUntouched, resources, finished: true, account);
                await store.SaveAsync(save, cancellationToken);
                // What it lacks now follows from what was saved: a read that failed here would look like nothing was.
                if (save.Profile is not null || save.Languages is not null)
                    account = null;
            }
            await EndAsync(cancellationToken, account);
        }, cancellationToken);
    }

    /// <param name="profile">Fill in the profile of a new account; any other keeps its own.</param>
    private StartSave Saving(bool profile, IReadOnlyList<StartResource> resources, bool finished, StartAccount? account = null)
    {
        var (owner, email) = _owner!.Value;
        return new(owner, email, Draft.Learning, !profile ? null : new StartProfile(StartDefaults.NameFor(account?.Name, email),
                Draft.ExplainIn, Draft.Learning, StartDefaults.DisplayLanguage(Draft.ExplainIn), StartDefaults.SessionMinutes, StartDefaults.Level),
            profile ? StartContent.Skill(owner, Draft, text, DateTime.UtcNow) : null, resources, finished,
            !profile && account?.LacksLanguage == true && !IsConflicting(account) ? WithMissing(account) : null);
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
            await WriteDraftAsync(after with { Tapped = [], Level = 0, WordsDone = false }, cancellationToken);
            Show(StartStep.Open);
        }, cancellationToken);

    private void Show(StartStep step, StartProblem problem = StartProblem.None)
    {
        var list = List;
        State = new StartState(step, Draft.Learning, Draft.ExplainIn, list,
            StartContent.Tapped(Draft, list).Select(word => word.Term).ToArray(), _owner is not null,
            step == StartStep.Account || step == StartStep.Words && !_languagesFromAccount, problem, _owner?.Id, _followsChoice, _asks.Learning, _asks.ExplainIn,
            list is null ? null : LevelWords.For(Draft.Learning, Draft.ExplainIn), list is null ? 0 : StartContent.Level(Draft), StartContent.Count(Draft, list));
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
        _draft = draft = _owner is null || draft.IsAnothers(AccountKey) && State.Step != StartStep.Question ? draft : draft.UsedWith(AccountKey);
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
