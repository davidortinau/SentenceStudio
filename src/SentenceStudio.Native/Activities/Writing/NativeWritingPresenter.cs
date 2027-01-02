using SentenceStudio.Data.Stores;
using System.Collections.Immutable;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SentenceStudio.Data;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.Native;

/// <summary>
/// Writing (source UI/Pages/Writing.razor, activities.md 6). Four
/// target-language Word blocks, free sentence entry, AI grading with the
/// source GradeSentence prompt, a translate helper, the feedback on each
/// sentence, and after three of them a finish that lists what was written. Every graded sentence writes a Writer UserActivity and scores the
/// loaded vocabulary through ExtractAndScoreVocabularyAsync (weight 1.5).
/// Unlike the source, every read and write is bound to the launch owner and
/// refused when that owner is absent or no longer active.
/// </summary>
public sealed class NativeWritingPresenter(
    NativeActivityOwner owner,
    NativeActivityTimer timer,
    ILearningResourceStore resources,
    INativeActivityVocabulary vocabularyWords,
    INativeWritingAi ai,
    IServiceScopeFactory scopes,
    NativePendingWrites pendingWrites,
    ILogger<NativeWritingPresenter> logger) : IDisposable
{
    public const int BlockCount = WritingActivityVocabularyFilter.BlockCount;
    public const string ScoringActivity = "Writing";
    public const float DifficultyWeight = 1.5f;

    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<VocabularyWord> _vocabulary = [];
    private readonly List<WrittenSentence> _sentences = [];
    private List<VocabularyWord> _blocks = [];
    private string? _resourceTitle;
    private WritingWords _words = WritingWords.None;
    private NativeActivityLaunch? _launch;
    private NativeWritingState _state = new(NativePhase.Idle);
    private ImmutableArray<NativeMessage> _notices = [];
    private string _draft = string.Empty;
    private bool _usingFocus;
    private bool _grading;
    private bool _translating;
    private WrittenSentence? _feedback;
    private NativeWritingMeaning? _meaning;
    private string _targetLanguage = string.Empty;
    private string _nativeLanguage = string.Empty;
    private long _generation;
    private bool _disposed;
    private bool _exited;

    public NativeWritingState State =>
        _launch is not null && !owner.IsActive(_launch.UserId)
            && _state.Destination != NativeDestination.TodaysPlan
            ? new(NativePhase.Blocked, ErrorKey: NativeWritingText.Unavailable)
            : _state;

    public event Action<NativeWritingState>? StateChanged;

    public async Task<NativeWritingState> OpenAsync(
        NativeActivityLaunch launch, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(launch);
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_launch is not null)
                return State;
            _launch = launch;
            Publish(new(NativePhase.Loading));
            if (launch.Route != NativeActivityCatalog.Writing
                || !owner.IsActive(launch.UserId)
                || !await timer.StartAsync(launch, cancellationToken))
                return Refuse();
            return await LoadCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Typing updates the draft without publishing, so a re-render never
    /// interrupts IME composition; heads refresh Grade/Translate availability
    /// from <see cref="State"/> themselves.
    /// </summary>
    public void SetDraft(string? value)
    {
        // After the sentence is graded the field may still report it, and that is not the next one.
        if (!_state.IsWriting)
            return;
        var text = value ?? string.Empty;
        // The meaning is of the sentence it was asked for.
        if (text != _draft)
            _meaning = null;
        _draft = text;
        _state = _state with { Draft = _draft, Meaning = _meaning };
    }

    /// <summary>Source UseVocab: tapping a block appends its word to the sentence.</summary>
    public async Task<NativeWritingState> UseBlockAsync(
        int index, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            if (!_state.IsWriting || _grading || index < 0 || index >= _blocks.Count)
                return State;
            var word = NativeShownTerm.Of(_blocks[index].TargetLanguageTerm);
            _draft = string.IsNullOrEmpty(_draft) ? word : $"{_draft.TrimEnd()} {word}";
            _meaning = null;
            // A message stays until the learner's next action.
            _notices = [];
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Source ShuffleVocab: the next four blocks (focus mode walks the plan's words in order).
    /// With no word beyond the ones showing, the tap says so instead of doing nothing (issue 433).
    /// </summary>
    public async Task<NativeWritingState> ShuffleAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            if (!_state.IsWriting)
                return State;
            Shuffle();
            // A message stays until the learner's next action.
            _notices = WritingActivityVocabularyFilter.CanOfferNewBlocks(_vocabulary)
                ? []
                : [new(NativeMessageKind.Info, NativeWritingText.NoMoreVocabulary)];
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<NativeWritingState> DismissNoticesAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            _notices = [];
            return Publish(_state with { Notices = _notices });
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Source GradeMe. The AI call runs outside the gate so Back stays
    /// responsive; an exit or owner change while it runs discards the result
    /// without writing anything.
    /// </summary>
    public async Task<NativeWritingState> GradeAsync(CancellationToken cancellationToken = default)
    {
        string sentence;
        string?[] offered;
        string userId;
        long generation;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            if (!_state.IsWriting || _grading
                || string.IsNullOrWhiteSpace(_draft))
                return State;
            _grading = true;
            _notices = [];
            sentence = _draft;
            offered = [.. _blocks.Select(word => word.TargetLanguageTerm)];
            userId = _launch!.UserId;
            generation = _generation;
            PublishReady();
        }
        finally
        {
            _gate.Release();
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, _lifetime.Token);
        GradeResponse? grade = null;
        Exception? failure = null;
        try
        {
            var (target, native) = await LanguagesAsync(userId);
            grade = await ai.GradeAsync(userId, sentence, target, native, linked.Token);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            failure = null;
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        try
        {
            await _gate.WaitAsync(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return _state;
        }
        try
        {
            _grading = false;
            // Exit or an owner change superseded the grade: nothing is recorded.
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            if (generation != _generation)
                return RepublishIdle();
            if (linked.IsCancellationRequested)
                return PublishSession();
            if (failure is not null || grade is null)
            {
                if (failure is not null)
                    logger.LogError(failure, "Writing could not grade a sentence.");
                else
                    logger.LogWarning("Writing grading returned no verdict.");
                _notices = [new(NativeMessageKind.Error, NativeWritingText.GradeFailed)];
                return PublishSession();
            }
            return await ApplyGradeAsync(userId, sentence, offered, grade);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Source TranslationService.TranslateAsync: the owner's own vocabulary
    /// first (target then native term), else the AI Translate prompt. The
    /// source also saved the AI result as a new resource-less VocabularyWord;
    /// native does not (owner-scoped sync refuses such a word). Instead a
    /// successful translation joins the lookup history,
    /// after it is shown and outside the gate.
    /// </summary>
    public async Task<NativeWritingState> TranslateAsync(
        CancellationToken cancellationToken = default)
    {
        string text;
        string userId;
        string? resourceId;
        long generation;
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            if (!_state.IsWriting || _translating
                || string.IsNullOrWhiteSpace(_draft))
                return State;
            _translating = true;
            _notices = [];
            text = _draft;
            userId = _launch!.UserId;
            resourceId = _launch.ResourceIds.IsDefaultOrEmpty ? null : _launch.ResourceIds[0];
            generation = _generation;
            PublishReady();
        }
        finally
        {
            _gate.Release();
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(
            cancellationToken, _lifetime.Token);
        string? translation = null;
        // Where the translation came from; the lookup history derives the direction from it.
        var origin = VocabularyLookupOrigin.OwnedTargetTerm;
        Exception? failure = null;
        try
        {
            var existing = await vocabularyWords.GetWordByTargetTermAsync(text, userId);
            if (!string.IsNullOrEmpty(existing?.NativeLanguageTerm))
                translation = existing.NativeLanguageTerm;
            else
            {
                existing = await vocabularyWords.GetWordByNativeTermAsync(text, userId);
                if (!string.IsNullOrEmpty(existing?.TargetLanguageTerm))
                {
                    translation = existing.TargetLanguageTerm;
                    origin = VocabularyLookupOrigin.OwnedNativeTerm;
                }
                else if (owner.IsActive(userId))
                {
                    translation = (await ai.TranslateAsync(userId, text, _nativeLanguage, linked.Token))?.Trim();
                    origin = VocabularyLookupOrigin.TranslatedToEnglish;
                }
            }
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        try
        {
            await _gate.WaitAsync(_lifetime.Token);
        }
        catch (OperationCanceledException)
        {
            return _state;
        }
        NativeWritingState shown;
        var succeeded = false;
        try
        {
            _translating = false;
            // Exit or an owner change: nothing is shown or recorded.
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            succeeded = failure is null && !linked.IsCancellationRequested
                && !string.IsNullOrWhiteSpace(translation);
            // Continue practice superseded the translation: drop it, but clear its busy state.
            // The lookup still happened, so it is still recorded.
            if (generation != _generation)
                shown = RepublishIdle();
            else if (linked.IsCancellationRequested)
                shown = PublishSession();
            else if (!succeeded)
            {
                if (failure is not null)
                    logger.LogError(failure, "Writing could not translate the sentence.");
                // As below: only while it is still about the sentence on the line.
                if (text == _draft && _state.IsWriting)
                    _notices = [new(NativeMessageKind.Error, NativeWritingText.TranslateFailed)];
                shown = PublishSession();
            }
            else
            {
                // An owned word's term is shown without the white space it was stored with
                // (issue 356); the lookup history below trims what it records for itself.
                // The sentence was changed while it was being translated: what came back is not about it.
                if (text == _draft && _feedback is null)
                    _meaning = new(NativeShownTerm.Of(translation), origin == VocabularyLookupOrigin.OwnedNativeTerm);
                shown = PublishSession();
            }
        }
        finally
        {
            _gate.Release();
        }
        if (succeeded)
            await RecordLookupAsync(userId, new VocabularyLookupEntry(text, translation!,
                origin, VocabularyLookupActivity.Writing, resourceId));
        return shown;
    }

    /// <summary>
    /// Adds a shown translation to the lookup history. A failure is logged; the learner keeps the
    /// translation, and nothing else depends on the history entry.
    /// </summary>
    private async Task RecordLookupAsync(string userId, VocabularyLookupEntry entry)
    {
        if (!owner.IsActive(userId))
            return;
        try
        {
            using var scope = scopes.CreateScope();
            var status = await scope.ServiceProvider.GetRequiredService<INativeLookupRecorder>()
                .RecordAsync(userId, entry);
            if (status == VocabularyLookupRecordStatus.Recorded)
                pendingWrites.MarkPending(userId);
            else
                logger.LogWarning("Writing did not record a lookup: {Status}.", status);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Writing could not record a lookup.");
        }
    }

    /// <summary>From the feedback on to the next sentence, with other words.</summary>
    public async Task<NativeWritingState> WriteAnotherAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            if (_state.Phase != NativePhase.Ready || _feedback is null)
                return State;
            _feedback = null;
            _notices = [];
            return PublishReady();
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>The finish, from three graded sentences on.</summary>
    public async Task<NativeWritingState> EndSessionAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            if (!_state.CanEndSession)
                return State;
            _notices = [];
            _feedback = null;
            return Publish(Snapshot(NativePhase.Summary));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Source ContinueAfterSummary: clear the session and reload vocabulary; the timer keeps running.</summary>
    public async Task<NativeWritingState> ContinueAsync(
        CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Exited)
                return State;
            if (!Active())
                return Refuse();
            if (!_state.CanContinue || _grading)
                return State;
            _generation++;
            _sentences.Clear();
            Publish(new(NativePhase.Loading));
            return await LoadCoreAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Back / Done / Go Back: stop and save the timer, then return to the Dashboard.</summary>
    public async Task<NativeWritingState> ExitAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            _generation++;
            _exited = true;
            string? errorKey = null;
            try
            {
                if (await timer.StopAsync(cancellationToken) == NativeActivityStop.Failed)
                    errorKey = NativeText.SaveFailed;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Writing could not save its activity minutes.");
                errorKey = NativeText.SaveFailed;
            }
            return Publish(new(NativePhase.Ready, NativeDestination.TodaysPlan,
                ErrorKey: errorKey,
                HasPendingSync: _launch is not null && pendingWrites.IsPending(_launch.UserId)));
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<NativeWritingState> ApplyGradeAsync(
        string userId, string sentence, string?[] offered, GradeResponse grade)
    {
        var written = WrittenSentence.Of(sentence, grade).Offered(offered, grade);
        _sentences.Add(written);
        if (_state.Phase == NativePhase.Ready)
            _feedback = written;

        var saveFailed = false;
        using (var scope = scopes.CreateScope())
        {
            try
            {
                var activities = scope.ServiceProvider.GetRequiredService<INativeUserActivityWriter>();
                var saved = await activities.SaveAsync(NativeUserActivity.Create(
                    userId, Activity.Writer, sentence, grade.Accuracy, grade.Fluency));
                if (saved < 0)
                {
                    logger.LogError("Writing could not save its UserActivity row.");
                    saveFailed = true;
                }
                else
                    pendingWrites.MarkPending(userId);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Writing could not save its UserActivity row.");
                saveFailed = true;
            }

            if (owner.IsActive(userId))
            {
                try
                {
                    var progress = scope.ServiceProvider.GetRequiredService<IVocabularyProgressService>();
                    var results = await progress.ExtractAndScoreVocabularyAsync(
                        grade.VocabularyAnalysis, [.. _vocabulary], userId,
                        ScoringActivity, DifficultyWeight);
                    if (results.Count > 0)
                        pendingWrites.MarkPending(userId);
                    scope.ServiceProvider.GetService<ProgressCacheService>()?.InvalidateVocabSummary();
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Writing could not score vocabulary for a graded sentence.");
                    saveFailed = true;
                }
            }
        }

        if (!owner.IsActive(userId))
            return Refuse();
        // The next sentence begins with an empty line and other words.
        _draft = string.Empty;
        _meaning = null;
        Shuffle();
        _notices = saveFailed ? [new(NativeMessageKind.Error, NativeText.SaveFailed)] : [];
        return PublishSession();
    }

    private async Task<(string Target, string Native)> LanguagesAsync(string userId)
    {
        using var scope = scopes.CreateScope();
        var profile = await scope.ServiceProvider.GetRequiredService<IUserProfileStore>()
            .GetByIdAsync(userId);
        return (string.IsNullOrWhiteSpace(profile?.TargetLanguage) ? "Korean" : profile.TargetLanguage,
            string.IsNullOrWhiteSpace(profile?.NativeLanguage) ? "English" : profile.NativeLanguage);
    }

    private async Task<NativeWritingState> LoadCoreAsync(CancellationToken cancellationToken)
    {
        var launch = _launch!;
        var userId = launch.UserId;
        _vocabulary.Clear();
        _blocks = [];
        _notices = [];
        _draft = string.Empty;
        _meaning = null;
        _feedback = null;
        _usingFocus = false;
        _resourceTitle = null;
        _words = WritingWords.None;
        try
        {
            (_targetLanguage, _nativeLanguage) = await LanguagesAsync(userId);
            if (!launch.FocusVocabularyIds.IsDefaultOrEmpty)
            {
                var owned = await resources.GetVocabularyWordsInTargetLanguageAsync(userId);
                var selected = FocusVocabularySelection.SelectFocusWords(owned, launch.FocusVocabularyIds);
                var words = WritingActivityVocabularyFilter.FilterToWordsOnly(selected);
                _usingFocus = words.Count > 0;
                if (_usingFocus)
                    _words = launch.PlanItemId is null
                        ? await ReadAsync((progress, _) => progress.GetProgressForWordsAsync([.. words.Select(word => word.Id)], userId),
                            (byWord, _, _, _) => WritingWords.Picked(words, byWord))
                        : await ReadAsync((progress, _) => progress.GetAllProgressDictionaryAsync(userId),
                            (byWord, reviewed, start, mode) => WritingWords.Choose(words, owned, byWord, reviewed, start, mode));
                if (!_usingFocus)
                    logger.LogWarning("Writing focus vocabulary had no Word entries ({Count} selected); using the source resource fallback.", selected.Count);
            }
            if (!owner.IsActive(userId))
                return Refuse();

            if (!_usingFocus)
            {
                var resourceId = launch.ResourceIds.IsDefaultOrEmpty ? null : launch.ResourceIds[0];
                if (string.IsNullOrWhiteSpace(resourceId))
                    return Empty(new(NativeMessageKind.Warning, NativeWritingText.SelectResource));
                cancellationToken.ThrowIfCancellationRequested();
                var resource = await resources.GetResourceAsync(resourceId, userId);
                if (!owner.IsActive(userId))
                    return Refuse();
                if (resource?.UserProfileId != userId || resource.Vocabulary is not { Count: > 0 } words)
                    return Empty(new(NativeMessageKind.Warning, NativeWritingText.NoResourceVocabulary));

                List<VocabularyWord> usable = [];
                _resourceTitle = resource.Title ?? string.Empty;
                _words = await ReadAsync((progress, _) => progress.GetProgressForWordsAsync([.. words.Select(word => word.Id)], userId), (byWord, reviewed, start, mode) =>
                {
                    usable = VocabularyKnownRule.PracticePool(words.Where(FocusVocabularySelection.IsUsableVocabularyWord), word => byWord.GetValueOrDefault(word.Id), mode);
                    // Those never practiced have no order of their own.
                    return WritingWords.Choose(usable.OrderBy(_ => Random.Shared.Next()), usable, byWord, reviewed, start, mode);
                });
                if (!owner.IsActive(userId))
                    return Refuse();
                if (_words.Words.Count == 0 && usable.Count > 0)
                    logger.LogWarning("Writing filtered out all {Count} entries of its resource (no Word entries).", usable.Count);
            }
            cancellationToken.ThrowIfCancellationRequested();
            _vocabulary.AddRange(_words.Words);
            if (_vocabulary.Count == 0)
                return Empty(null);
            Shuffle();
            // A message stays until the learner's next action.
            _notices = [];
            return PublishReady();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogError(ex, "Writing could not load vocabulary.");
            return Empty(new(NativeMessageKind.Error, NativeWritingText.LoadFailed));
        }

        async Task<WritingWords> ReadAsync(Func<IVocabularyProgressService, CancellationToken, Task<Dictionary<string, VocabularyProgress>>> read,
            Func<Dictionary<string, VocabularyProgress>, IReadOnlyList<string>, DateTime, LearningMode, WritingWords> choose)
        {
            using var scope = scopes.CreateScope();
            var progress = scope.ServiceProvider.GetRequiredService<IVocabularyProgressService>();
            var date = scope.ServiceProvider.GetRequiredService<IPlanDateContext>();
            IReadOnlyList<string> reviewed = [];
            try
            {
                reviewed = await WritingWords.ReviewedTodayAsync(scope.ServiceProvider.GetRequiredService<IDailyReviewStore>(), userId, date, cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Only the order of the words needs it.
                logger.LogWarning(ex, "Writing could not read today's Daily Review.");
            }
            return choose(await read(progress, cancellationToken), reviewed, date.ToUtcMidnight(date.UserLocalDate), await progress.GetLearningModeAsync(userId));
        }
    }

    private void Shuffle() =>
        _blocks = WritingActivityVocabularyFilter.NextBlocks(_vocabulary, _blocks, inPlanOrder: true);

    private bool Exited => _exited || _state.Destination != NativeDestination.Activity;

    private bool Active() => _launch is not null && owner.IsActive(_launch.UserId);

    private NativeWritingState Empty(NativeMessage? notice)
    {
        _notices = notice is null ? [] : [notice];
        return Publish(new(NativePhase.Empty, Notices: _notices,
            ErrorKey: NativeWritingText.NoVocabulary));
    }

    private NativeWritingState Snapshot(NativePhase phase) => new(
        phase,
        Blocks: _blocks.Select((word, index) =>
            new NativeWritingBlock(index, word.Id, NativeShownTerm.Of(word.TargetLanguageTerm)))
            .ToImmutableArray(),
        Sentences: [.. _sentences],
        Feedback: _feedback,
        Meaning: _meaning,
        Draft: _draft,
        IsGrading: _grading,
        IsTranslating: _translating,
        TargetLanguage: _targetLanguage,
        NativeLanguage: _nativeLanguage,
        Notices: _notices,
        HasPendingSync: _launch is not null && pendingWrites.IsPending(_launch.UserId),
        From: _words.From(_blocks, _resourceTitle, plan: _usingFocus && _launch?.PlanItemId is not null));

    private NativeWritingState PublishReady() => Publish(Snapshot(NativePhase.Ready));

    /// <summary>Republishes the current page: a grade finishing after End session updates the summary instead of reopening the input.</summary>
    private NativeWritingState PublishSession() =>
        Publish(Snapshot(_state.Phase == NativePhase.Summary ? NativePhase.Summary : NativePhase.Ready));

    /// <summary>A superseded grade or translation still clears its busy flag on a live page.</summary>
    private NativeWritingState RepublishIdle() =>
        _state.Phase is NativePhase.Ready or NativePhase.Summary ? PublishSession() : State;

    private NativeWritingState Refuse()
    {
        _generation++;
        if (_exited)
            return State;
        return Publish(new(NativePhase.Blocked, ErrorKey: NativeWritingText.Unavailable));
    }

    private NativeWritingState Publish(NativeWritingState state)
    {
        _state = state;
        StateChanged?.Invoke(State);
        return State;
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _lifetime.Cancel();
        timer.Dispose();
    }
}
