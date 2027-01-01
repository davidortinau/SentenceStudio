using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Native.Device.Plans;
using SentenceStudio.Services;
using SentenceStudio.Services.Plans;
using SentenceStudio.Services.Starting;
using static SentenceStudio.Native.Tests.Device.Starting.StartHost;

namespace SentenceStudio.Native.Tests.Device.Starting;

/// <summary>The start on a device (docs/moeum.md, "Milestone 7"), from the first screen to the rows Study reads.</summary>
public sealed class StartTests : IDisposable
{
    // Twelve words from three places, as in the pictures.
    private static readonly string[] Twelve =
        ["진짜", "괜찮아요", "사랑해요", "미안해요", "왜", "같이", "학교", "선생님", "책", "물", "커피", "고양이"];

    private readonly StartHost _host = new();

    public void Dispose() => _host.Dispose();

    private static async Task TapAsync(StartPresenter start, params string[] words)
    {
        await start.StartAsync();
        foreach (var word in words)
            await start.ToggleAsync(word);
        await start.FinishWordsAsync();
    }

    [Fact]
    public async Task A_new_person_answers_taps_signs_up_and_Study_has_their_words()
    {
        var start = await _host.OpenSignedOutAsync();
        Assert.Equal((StartStep.Open, "Korean", "English"), (start.State.Step, start.State.Learning, start.State.ExplainIn));
        await TapAsync(start, Twelve);
        Assert.Equal((StartStep.Account, 12, true), (start.State.Step, start.State.Tapped.Count, start.State.CanGoBack));
        Assert.Empty(await _host.RowsAsync(A, "SELECT \"Id\" FROM \"LearningResource\""));

        // The API made the profile with the address for a name, English and Korean, 20 minutes and no level.
        await _host.RegisteredAsync(A, EmailA);
        await _host.SignInAsync(start, A, EmailA);

        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Null(_host.Draft);
        Assert.Equal(["jamie|English|Korean|English|15|A1"], await _host.RowsAsync(A,
            """SELECT "Name", "NativeLanguage", "TargetLanguage", "DisplayLanguage", "PreferredSessionMinutes", "TargetCEFRLevel" FROM "UserProfile" """));
        Assert.Equal(["Words from an app|app|3", "Words from class|class|3", "Words from dramas|drama|6"], await _host.RowsAsync(A,
            """
            SELECT r."Title", r."SourceKind", COUNT(*) FROM "LearningResource" r
            JOIN "ResourceVocabularyMapping" m ON m."ResourceId" = r."Id" GROUP BY r."Id" ORDER BY r."Title"
            """));
        Assert.Equal(["Everyday Korean|Korean"], await _host.RowsAsync(A, "SELECT \"Title\", \"Language\" FROM \"SkillProfile\""));
        Assert.Equal(["괜찮아요|it is okay|괜찮다|adjective|Korean"], await _host.RowsAsync(A,
            """SELECT "TargetLanguageTerm", "NativeLanguageTerm", "Lemma", "PartOfSpeech", "Language" FROM "VocabularyWord" WHERE "TargetLanguageTerm" = '괜찮아요'"""));
        Assert.Equal(["Korean|level.current|cefr:A1", "|start.finished|true"], await _host.RowsAsync(A,
            "SELECT \"Language\", \"Name\", \"Value\" FROM \"LearnerSetting\" ORDER BY \"Name\""));
        Assert.Equal(0, _host.AiCalls);
    }

    [Fact]
    public async Task The_first_plan_is_a_quiz_of_these_words_and_one_longer_step_without_AI_or_a_connection()
    {
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, Twelve);
        await _host.RegisteredAsync(A, EmailA);
        await _host.SignInAsync(start, A, EmailA);
        _host.Online = false;

        using var lease = _host.Services.GetRequiredService<NativePlanLeaseFactory>().ForOwner(A);
        var (plan, _) = await ((DevicePlanService)lease.Service).CreateIfAbsentAsync(lease.LocalDate, () => { }, default);

        Assert.Equal([5, 10], plan.Items.Select(item => item.EstimatedMinutes));
        Assert.Equal(12, plan.FocusVocabularyIds.Count);
        Assert.Equal("VocabularyReview", plan.Items[0].ActivityType.ToString());
        Assert.Contains(plan.Items[1].ActivityType.ToString(), new[] { "Translation", "Cloze", "Writing" });
        Assert.Equal(0, _host.AiCalls);
    }

    [Fact]
    public async Task Saving_the_same_draft_again_changes_nothing_and_another_owner_gets_other_rows()
    {
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, Twelve);
        var draft = _host.Preferences.Get(StartDraft.StorageKey, "");
        await _host.RegisteredAsync(A, EmailA);
        await _host.SignInAsync(start, A, EmailA);
        var rows = await _host.AllRowsAsync(A);

        // The draft could not be removed before the app was closed.
        _host.Preferences.Set(StartDraft.StorageKey, draft);
        start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Null(_host.Draft);
        Assert.Equal(rows, await _host.AllRowsAsync(A));

        // The store alone, twice with the same content.
        var list = StartWords.For("Korean", "English", true)!;
        var parsed = StartDraft.FromStored(draft)!;
        for (var i = 0; i < 2; i++)
            await _host.Store.SaveAsync(new StartSave(A, EmailA, "Korean", null, StartContent.Skill(A, parsed, key => key, DateTime.UtcNow),
                StartContent.FromTapped(A, parsed, list, key => key, DateTime.UtcNow), true));
        Assert.Equal(rows, await _host.AllRowsAsync(A));

        _host.Preferences.Set(StartDraft.StorageKey, draft);
        await _host.RegisteredAsync(B, "Robin");
        start = await _host.OpenSignedInAsync(B, EmailB);
        Assert.Equal(StartStep.Done, start.State.Step);
        const string ids = "SELECT \"Id\" FROM \"VocabularyWord\" UNION SELECT \"Id\" FROM \"LearningResource\" UNION SELECT \"Id\" FROM \"SkillProfile\"";
        var theirs = await _host.RowsAsync(B, ids);
        Assert.Equal(12 + 3 + 1, theirs.Count);
        Assert.Empty(theirs.Intersect(await _host.RowsAsync(A, ids)));
        Assert.Equal(["Robin"], await _host.RowsAsync(B, "SELECT \"Name\" FROM \"UserProfile\""));
    }

    [Fact]
    public async Task Closed_right_after_the_commit_it_does_not_ask_and_does_not_save_again()
    {
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "물", "왜");
        await _host.RegisteredAsync(A, EmailA);
        _host.Store.ClosesAfterSaving = true;
        await _host.SignInAsync(start, A, EmailA);
        Assert.NotNull(_host.Draft);
        var rows = await _host.AllRowsAsync(A);

        _host.Store.ClosesAfterSaving = false;
        start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Null(_host.Draft);
        Assert.Equal(rows, await _host.AllRowsAsync(A));
    }

    [Fact]
    public async Task Closed_at_each_screen_it_opens_there_with_what_was_chosen()
    {
        var start = await _host.OpenSignedOutAsync();
        await start.ChooseExplainInAsync("Korean");
        Assert.Equal(("English", "Korean"), (start.State.Learning, start.State.ExplainIn));
        start = await _host.OpenSignedOutAsync();
        Assert.Equal((StartStep.Open, "English", "Korean"), (start.State.Step, start.State.Learning, start.State.ExplainIn));
        await start.ChooseExplainInAsync("English");
        await start.StartAsync();

        start = await _host.OpenSignedOutAsync();
        Assert.Equal(StartStep.Words, start.State.Step);
        await start.ToggleAsync("물");
        await start.ToggleAsync("왜");
        await start.ToggleAsync("물");
        await start.ToggleAsync("not on the list");

        start = await _host.OpenSignedOutAsync();
        Assert.Equal(StartStep.Words, start.State.Step);
        Assert.Equal(["왜"], start.State.Tapped);
        await start.FinishWordsAsync();

        start = await _host.OpenSignedOutAsync();
        Assert.Equal(StartStep.Account, start.State.Step);
        Assert.Equal(["왜"], start.State.Tapped);

        await start.BackAsync();
        Assert.Equal((StartStep.Words, 1), (start.State.Step, start.State.Tapped.Count));
        await start.BackAsync();
        Assert.Equal((StartStep.Open, false), (start.State.Step, start.State.CanGoBack));
        await start.StartAsync();
        Assert.Equal(["왜"], start.State.Tapped);
    }

    [Fact]
    public async Task Without_a_connection_it_waits_at_each_step_and_never_takes_an_account_for_new()
    {
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "물", "왜");
        _host.Online = false;

        // Registered, and the connection is lost before the first sync.
        await _host.SignInAsync(start, A, EmailA);
        Assert.Equal((StartStep.Checking, StartProblem.Offline), (start.State.Step, start.State.Problem));
        await start.RetryAsync();
        Assert.Equal((StartStep.Checking, StartProblem.Offline), (start.State.Step, start.State.Problem));
        start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal((StartStep.Checking, StartProblem.Offline), (start.State.Step, start.State.Problem));
        Assert.Equal(2, _host.Draft!.Tapped.Count);
        Assert.Empty(await _host.RowsAsync(A, "SELECT \"Id\" FROM \"UserProfile\""));

        await _host.RegisteredAsync(A, EmailA);
        _host.Online = true;
        _host.Store.Fails = true;
        await start.RetryAsync();
        Assert.Equal((StartStep.Saving, StartProblem.NotSaved), (start.State.Step, start.State.Problem));
        Assert.NotNull(_host.Draft);
        _host.Store.Fails = false;
        await start.RetryAsync();
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(["물", "왜"], await _host.TermsAsync(A));
    }

    [Fact]
    public async Task The_connection_lost_while_tapping_keeps_the_words_until_it_is_back()
    {
        await _host.RegisteredAsync(A, EmailA);
        var start = await _host.OpenSignedInAsync(A, EmailA);
        // Signed in first: the languages are asked, since registering only filled them in.
        Assert.Equal((StartStep.Open, true), (start.State.Step, start.State.SignedIn));
        await start.ShowAccountAsync();
        Assert.Equal(StartStep.Open, start.State.Step);
        await start.StartAsync();
        await start.ToggleAsync("물");
        _host.Online = false;
        await start.FinishWordsAsync();
        Assert.Equal((StartStep.Checking, StartProblem.Offline), (start.State.Step, start.State.Problem));
        _host.Online = true;
        await start.RetryAsync();
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(["물"], await _host.TermsAsync(A));
    }

    [Fact]
    public async Task An_account_with_words_is_asked_once_keeps_its_profile_and_links_the_word_it_has()
    {
        await _host.RegisteredAsync(A, "Jamie", "B2");
        await _host.WordAsync(A, "mine", " 친구 ");
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "친구", "집");
        await _host.SignInAsync(start, A, EmailA);
        Assert.Equal((StartStep.Question, 2), (start.State.Step, start.State.Tapped.Count));
        Assert.Equal([" 친구 "], await _host.TermsAsync(A));

        await start.AnswerAsync(true);
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal([" 친구 ", "집"], await _host.TermsAsync(A));
        Assert.Contains("mine", await _host.RowsAsync(A, "SELECT \"VocabularyWordId\" FROM \"ResourceVocabularyMapping\""));
        Assert.Equal(["Jamie|20|B2|-"], await _host.RowsAsync(A,
            "SELECT \"Name\", \"PreferredSessionMinutes\", \"TargetCEFRLevel\", \"DisplayLanguage\" FROM \"UserProfile\""));
        Assert.DoesNotContain("profile.update", string.Join(",", await _host.AllRowsAsync(A)));
        Assert.Equal(StartStep.Done, (await _host.OpenSignedInAsync(A, EmailA)).State.Step);
    }

    [Fact]
    public async Task No_to_the_question_drops_the_words_for_good()
    {
        await _host.RegisteredAsync(A, "Jamie", "B2");
        await _host.WordAsync(A, "mine", "친구");
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "집");
        await _host.SignInAsync(start, A, EmailA);
        // Closed at the question: it is asked again.
        start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal(StartStep.Question, start.State.Step);
        await start.AnswerAsync(false);
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Null(_host.Draft);
        Assert.Equal(["친구"], await _host.TermsAsync(A));
    }

    [Fact]
    public async Task An_account_set_up_without_words_sees_the_words_and_keeps_what_it_chose()
    {
        await _host.RegisteredAsync(A, "Jamie", "B2");
        var start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal((StartStep.Words, false), (start.State.Step, start.State.CanGoBack));
        await start.ToggleAsync("물");
        // Closed while tapping: still the words, not a question about them.
        start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal((StartStep.Words, 1), (start.State.Step, start.State.Tapped.Count));
        await start.FinishWordsAsync();
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(["물"], await _host.TermsAsync(A));
        Assert.Equal(["Jamie|Korean|20|B2"], await _host.RowsAsync(A,
            "SELECT \"Name\", \"TargetLanguage\", \"PreferredSessionMinutes\", \"TargetCEFRLevel\" FROM \"UserProfile\""));
        Assert.Empty(await _host.RowsAsync(A, "SELECT \"Id\" FROM \"SkillProfile\""));
    }

    [Theory]
    [InlineData("Korean")]
    [InlineData("German")]
    public async Task An_account_set_up_gets_no_words_it_did_not_tap(string studies)
    {
        await _host.RegisteredAsync(A, "Jamie", "B2", studies);
        var start = await _host.OpenSignedInAsync(A, EmailA);
        if (studies == "Korean")
            await start.SkipWordsAsync();
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Empty(await _host.TermsAsync(A));
        Assert.Empty(await _host.RowsAsync(A, "SELECT \"Id\" FROM \"LearningResource\""));
        Assert.Equal(0, _host.AiCalls);
        // And it is not asked at the next launch.
        Assert.Equal(StartStep.Done, (await _host.OpenSignedInAsync(A, EmailA)).State.Step);
    }

    /// <summary>An existing learner is never taken for new: one trace is enough.</summary>
    [Theory]
    [InlineData("""INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title") VALUES ('r', 0, @at, @at, @owner, 'R')""")]
    [InlineData("""INSERT INTO "SkillProfile" ("Id", "Title", "Language", "UserProfileId", "IsArchived", "CreatedAt", "UpdatedAt") VALUES ('s', 'S', 'Korean', @owner, 1, @at, @at)""")]
    [InlineData("""INSERT INTO "UserActivity" ("Id", "UserProfileId", "Accuracy", "Fluency", "CreatedAt", "UpdatedAt") VALUES ('u', @owner, 1, 1, @at, @at)""")]
    [InlineData("""INSERT INTO "DailyPlan" ("Id", "UserProfileId", "Date", "GeneratedAtUtc", "Strategy", "CreatedAt", "UpdatedAt") VALUES ('p', @owner, @at, @at, 'deterministic', @at, @at)""")]
    [InlineData("""UPDATE "UserProfile" SET "PreferredSessionMinutes" = 30""")]
    [InlineData("""UPDATE "UserProfile" SET "TargetLanguage" = 'German'""")]
    [InlineData("""UPDATE "UserProfile" SET "DisplayLanguage" = 'Korean'""")]
    [InlineData("""UPDATE "UserProfile" SET "LearningMode" = 'PracticeLed'""")]
    [InlineData("""UPDATE "UserProfile" SET "CreatedAt" = '2026-12-31 23:59:59.0000000'""")]
    public async Task One_trace_of_a_learner_keeps_the_account_as_it_is(string trace)
    {
        await _host.RegisteredAsync(A, "Jamie");
        Assert.True((await _host.Store.LookAsync(A, []))!.IsUntouched);
        await _host.ExecAsync(A, trace);
        Assert.False((await _host.Store.LookAsync(A, []))!.IsUntouched);
        var before = await _host.RowsAsync(A, "SELECT * FROM \"UserProfile\"");

        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "물");
        await _host.SignInAsync(start, A, EmailA);
        Assert.Equal(StartStep.Question, start.State.Step);
        await start.AnswerAsync(true);
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(before, await _host.RowsAsync(A, "SELECT * FROM \"UserProfile\""));
    }

    [Theory]
    [InlineData("", "Korean", "B2")]
    [InlineData("German", "", "B2")]
    [InlineData("", "", null)]
    public async Task A_blank_language_is_asked_for_and_nothing_else_of_the_profile_changes(string explainIn, string learning, string? level)
    {
        await _host.RegisteredAsync(A, "Jamie", level, learning);
        await _host.ExecAsync(A, $"UPDATE \"UserProfile\" SET \"NativeLanguage\" = '{explainIn}'");
        await _host.WordAsync(A, "mine", "친구");
        _host.Online = false;
        Assert.Equal(StartProblem.Offline, (await _host.OpenSignedInAsync(A, EmailA)).State.Problem);
        _host.Online = true;
        var start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal((StartStep.Open, learning == "", explainIn == ""), (start.State.Step, start.State.AsksLearning, start.State.AsksExplainIn));
        Assert.NotEqual(start.State.Learning, start.State.ExplainIn);
        // The language that is there is not asked for, so choosing it again for the other does nothing.
        if (explainIn != "")
            await start.ChooseLearningAsync(explainIn);
        if (learning != "")
            await start.ChooseExplainInAsync(learning);
        await start.ChooseLearningAsync("Spanish");
        await start.ChooseExplainInAsync("French");
        await start.StartAsync();
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal([$"Jamie|{(explainIn == "" ? "French" : explainIn)}|{(learning == "" ? "Spanish" : learning)}|20|{level ?? "-"}|-"], await _host.RowsAsync(A,
            """SELECT "Name", "NativeLanguage", "TargetLanguage", "PreferredSessionMinutes", "TargetCEFRLevel", "DisplayLanguage" FROM "UserProfile" """));
        Assert.Equal(["친구"], await _host.TermsAsync(A));
        Assert.Equal(StartStep.Done, (await _host.OpenSignedInAsync(A, EmailA)).State.Step);
    }

    [Theory]
    // The draft explains in the account's own language to learn, or teaches the one it has things explained in.
    [InlineData("", "English", "Korean", "English")]
    [InlineData("English", "", "English", "Korean")]
    public async Task A_language_nobody_chose_is_never_saved_it_is_asked_for(string explainIn, string learning, string draftLearning, string draftExplainIn)
    {
        await _host.RegisteredAsync(A, "Jamie", "B2", learning);
        await _host.ExecAsync(A, $"UPDATE \"UserProfile\" SET \"NativeLanguage\" = '{explainIn}'");
        await _host.WordAsync(A, "mine", "friend", "English");
        _host.Preferences.Set(StartDraft.StorageKey, (StartDraft.New(draftLearning, draftExplainIn) with { LanguagesChosen = true, WordsDone = true }).ToStored());
        var start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal((StartStep.Open, learning == "", explainIn == ""), (start.State.Step, start.State.AsksLearning, start.State.AsksExplainIn));
        await (learning == "" ? start.ChooseLearningAsync("French") : start.ChooseExplainInAsync("French"));
        await start.StartAsync();
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal([$"{(explainIn == "" ? "French" : explainIn)}|{(learning == "" ? "French" : learning)}"],
            await _host.RowsAsync(A, "SELECT \"NativeLanguage\", \"TargetLanguage\" FROM \"UserProfile\""));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_was_saved_is_never_called_not_saved_when_nothing_can_be_read_after_it(bool lacksLanguage)
    {
        await _host.RegisteredAsync(A, "Jamie", lacksLanguage ? "B2" : null, lacksLanguage ? "English" : "Korean");
        if (lacksLanguage)
            await _host.ExecAsync(A, "UPDATE \"UserProfile\" SET \"NativeLanguage\" = ''");
        _host.Preferences.Set(StartDraft.StorageKey, (StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, Tapped = ["물"] }).ToStored());
        _host.Store.LooksFailAfterSaving = true;
        var start = await _host.OpenSignedInAsync(A, EmailA);
        if (lacksLanguage)
            await start.AnswerAsync(true);
        Assert.Equal((lacksLanguage ? StartStep.Open : StartStep.Done, StartProblem.None), (start.State.Step, start.State.Problem));
        Assert.Equal(["물"], await _host.TermsAsync(A));
    }

    [Fact]
    public async Task Words_agreed_to_are_kept_when_a_language_has_to_be_asked_for()
    {
        await _host.RegisteredAsync(A, "Jamie", "B2", "English");
        await _host.ExecAsync(A, "UPDATE \"UserProfile\" SET \"NativeLanguage\" = ''");
        _host.Preferences.Set(StartDraft.StorageKey, (StartDraft.New("Korean", "English") with { LanguagesChosen = true, WordsDone = true, Tapped = ["물"] }).ToStored());
        var start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal(StartStep.Question, start.State.Step);
        await start.AnswerAsync(true);
        Assert.Equal((StartStep.Open, true), (start.State.Step, start.State.AsksExplainIn));
        Assert.Equal(["물"], await _host.TermsAsync(A));
        // Closed here, it is asked again.
        start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal(StartStep.Open, start.State.Step);
        await start.ChooseExplainInAsync("German");
        await start.StartAsync();
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(["German|English"], await _host.RowsAsync(A, "SELECT \"NativeLanguage\", \"TargetLanguage\" FROM \"UserProfile\""));
    }

    [Fact]
    public async Task After_a_reload_an_account_set_up_cannot_go_back_to_languages_that_would_not_count()
    {
        await _host.RegisteredAsync(A, "Jamie", "B2");
        var start = await _host.OpenSignedInAsync(A, EmailA);
        await start.ToggleAsync("물");
        start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal((StartStep.Words, false), (start.State.Step, start.State.CanGoBack));
        await start.BackAsync();
        Assert.Equal(StartStep.Words, start.State.Step);
    }

    /// <summary>
    /// Whatever an account holds and whatever was chosen before: once the start says Study, the router does not send
    /// anybody back to it.
    /// </summary>
    [Fact]
    public async Task No_account_is_sent_from_Study_back_to_the_start()
    {
        var states = from native in new[] { "English", "", " ", "Italian" }
            from target in new[] { "Korean", "", "German", "Italian" }
            from level in new[] { null, "B2" }
            from words in new[] { 0, 1 }
            from age in new[] { -1, 1 }
            from draft in new[] { "", "chosen", "tapped", "tapped by another", "setting up" }
            select (native, target, level, words, age, draft);
        var profiles = Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions
            .GetRequiredService<SentenceStudio.Data.Stores.IUserProfileAppStore>(_host.Services);
        foreach (var online in new[] { true, false })
            foreach (var state in states)
            {
                var owner = Guid.NewGuid().ToString();
                _host.Scope.Owner = owner;
                _host.Preferences.Remove(StartDraft.StorageKey);
                _host.Online = online;
                await _host.RegisteredAsync(owner, "Jamie", state.level, state.target, StartDefaults.NewAccountsFrom.AddDays(state.age));
                await _host.ExecAsync(owner, $"UPDATE \"UserProfile\" SET \"NativeLanguage\" = '{state.native}'");
                if (state.words > 0)
                    await _host.WordAsync(owner, "w" + owner, "친구");
                if (state.draft.Length > 0)
                {
                    var draft = StartDraft.New("Korean", "English") with { LanguagesChosen = true, SettingUp = state.draft == "setting up",
                        WordsDone = true, Tapped = state.draft.StartsWith("tapped", StringComparison.Ordinal) ? ["물"] : [] };
                    _host.Preferences.Set(StartDraft.StorageKey, (state.draft == "tapped by another" ? draft with { For = "other" } : draft).ToStored());
                }
                var router = new PostLoginRouter(new NoOpSyncService(), profiles,
                    Microsoft.Extensions.Logging.Abstractions.NullLogger<PostLoginRouter>.Instance, _host.Store, _host);
                for (var visit = 0; (await router.DecideRouteAsync(owner)).Path != "/"; visit++)
                {
                    Assert.True(visit == 0, $"bounced: {state}, online {online}");
                    var start = await _host.OpenSignedInAsync(owner, EmailA);
                    for (var turn = 0; start.State.Step != StartStep.Done; turn++)
                    {
                        Assert.True(turn < 12, $"never ends at {start.State}: {state}");
                        if (start.State.Problem != StartProblem.None)
                        {
                            _host.Online = true;
                            await start.RetryAsync();
                        }
                        else if (start.State.Step == StartStep.Open)
                            await start.StartAsync();
                        else if (start.State.Step == StartStep.Words)
                            await start.SkipWordsAsync();
                        else
                            await start.AnswerAsync(turn % 2 == 0);
                    }
                }
            }
    }

    [Fact]
    public async Task Smart_lists_the_server_made_are_no_trace_of_a_learner()
    {
        await _host.RegisteredAsync(A, "Jamie");
        await _host.ExecAsync(A, """INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title") VALUES ('r', 1, @at, @at, @owner, 'New Words')""");
        Assert.True((await _host.Store.LookAsync(A, []))!.IsUntouched);
    }

    [Fact]
    public async Task Words_tapped_while_signed_in_are_offered_to_the_next_account_first()
    {
        await _host.RegisteredAsync(A, EmailA);
        var start = await _host.OpenSignedInAsync(A, EmailA);
        await start.StartAsync();
        await start.ToggleAsync("물");
        await _host.RegisteredAsync(B, EmailB);
        start = await _host.OpenSignedInAsync(B, EmailB);
        Assert.Equal(StartStep.Question, start.State.Step);
        Assert.Empty(await _host.TermsAsync(B));
    }

    [Fact]
    public async Task The_yes_is_remembered_when_the_connection_is_lost_after_it()
    {
        await _host.RegisteredAsync(A, "Jamie", "B2");
        await _host.WordAsync(A, "mine", "친구");
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "집");
        await _host.SignInAsync(start, A, EmailA);
        _host.Online = false;
        await start.AnswerAsync(true);
        Assert.Equal(StartProblem.Offline, start.State.Problem);
        _host.Online = true;
        start = await _host.OpenSignedInAsync(A, EmailA);
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(["집", "친구"], await _host.TermsAsync(A));
    }

    [Fact]
    public async Task A_starter_list_that_is_there_already_does_not_swallow_the_words()
    {
        await _host.RegisteredAsync(A, "Jamie");
        await _host.ExecAsync(A, """INSERT INTO "LearningResource" ("Id", "IsSmartResource", "CreatedAt", "UpdatedAt", "UserProfileId", "Title", "Language", "Tags") VALUES ('old', 0, @at, @at, @owner, 'R', 'Korean', 'starter')""");
        var draft = StartDraft.New("Korean", "English");
        var made = StartContent.Starter(A, draft, StarterPack.ForLanguage("Korean")!, key => key, DateTime.UtcNow);
        // One of its words was made by an earlier try and renamed since.
        await _host.WordAsync(A, made.Words[0].Id, "renamed");
        await _host.Store.SaveAsync(new StartSave(A, null, "Korean", null, StartContent.Skill(A, draft, key => key, DateTime.UtcNow), [made], true));
        Assert.Equal(["20"], await _host.RowsAsync(A, $"SELECT COUNT(*) FROM \"ResourceVocabularyMapping\" WHERE \"ResourceId\" = '{made.Resource.Id}'"));
    }

    [Fact]
    public async Task An_existing_learner_opens_Study_with_and_without_a_connection()
    {
        await _host.RegisteredAsync(A, "Jamie", "B2");
        await _host.WordAsync(A, "mine", "친구");
        var rows = await _host.AllRowsAsync(A);
        Assert.Equal(StartStep.Done, (await _host.OpenSignedInAsync(A, EmailA)).State.Step);
        // Nothing to decide, so it does not wait for the network either.
        Assert.Equal(0, _host.Confirmations);
        _host.Online = false;
        Assert.Equal(StartStep.Done, (await _host.OpenSignedInAsync(A, EmailA)).State.Step);

        // Words tapped before this sign-in wait for a connection, and do not keep the learner from Study.
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "집");
        await _host.SignInAsync(start, A, EmailA);
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.NotNull(_host.Draft);
        _host.Online = true;
        Assert.Equal(StartStep.Question, (await _host.OpenSignedInAsync(A, EmailA)).State.Step);
        Assert.Equal(rows, await _host.AllRowsAsync(A));
    }

    [Fact]
    public async Task Words_registered_for_one_address_are_offered_to_another_account_before_it_gets_them()
    {
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "물");
        await start.RegisteringAsync(EmailA);
        Assert.DoesNotContain("jamie", _host.Preferences.Get(StartDraft.StorageKey, ""), StringComparison.OrdinalIgnoreCase);

        await _host.RegisteredAsync(B, "Robin");
        start = await _host.OpenSignedInAsync(B, EmailB);
        Assert.Equal(StartStep.Question, start.State.Step);
        await start.AnswerAsync(false);
        // B is new as well, and starts from the first screen with nothing of A's.
        Assert.Equal((StartStep.Open, 0), (start.State.Step, start.State.Tapped.Count));
        Assert.Empty(await _host.TermsAsync(B));
    }

    [Fact]
    public async Task An_address_that_was_refused_leaves_the_words_to_the_next_one_tried_and_an_accepted_one_does_not()
    {
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "물");
        await start.RegisteringAsync("taken@example.test");
        await start.NotRegisteredAsync();
        Assert.Null(_host.Draft!.For);
        await start.RegisteringAsync(EmailA);
        var mine = _host.Draft!.For;
        await start.RegisteringAsync(EmailB);
        Assert.Equal(mine, _host.Draft!.For);
    }

    [Fact]
    public async Task The_address_confirmed_later_gets_its_words_without_a_question()
    {
        var start = await _host.OpenSignedOutAsync();
        await TapAsync(start, "물");
        await start.RegisteringAsync(EmailA);
        Assert.Equal(StartStep.Account, (await _host.OpenSignedOutAsync()).State.Step);
        await _host.RegisteredAsync(A, "Jamie");
        start = await _host.OpenSignedInAsync(A, " Jamie@Example.test ");
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(["물"], await _host.TermsAsync(A));
    }

    [Fact]
    public async Task Skipping_gives_the_reviewed_starter_words_without_AI()
    {
        var start = await _host.OpenSignedOutAsync();
        await start.StartAsync();
        await start.ToggleAsync("물");
        await start.SkipWordsAsync();
        await _host.RegisteredAsync(A, EmailA);
        await _host.SignInAsync(start, A, EmailA);
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(["Starter words|starter,vocabulary|-|20"], await _host.RowsAsync(A,
            """
            SELECT r."Title", r."Tags", r."SourceKind", COUNT(*) FROM "LearningResource" r
            JOIN "ResourceVocabularyMapping" m ON m."ResourceId" = r."Id" GROUP BY r."Id"
            """));
        Assert.Equal(0, _host.AiCalls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_language_without_a_list_skips_the_words_and_asks_the_AI(bool closeWhenItFails)
    {
        var start = await _host.OpenSignedOutAsync();
        await start.ChooseLearningAsync("German");
        await start.StartAsync();
        Assert.Equal(StartStep.Account, start.State.Step);
        await start.BackAsync();
        Assert.Equal(StartStep.Open, start.State.Step);
        await start.StartAsync();
        _host.AiWorks = false;
        await _host.RegisteredAsync(A, EmailA);
        await _host.SignInAsync(start, A, EmailA);
        Assert.Equal((StartStep.Saving, StartProblem.NoStarterWords), (start.State.Step, start.State.Problem));
        // The account is set up already, and the start is not over.
        Assert.Equal(["German|15|A1"], await _host.RowsAsync(A,
            "SELECT \"TargetLanguage\", \"PreferredSessionMinutes\", \"TargetCEFRLevel\" FROM \"UserProfile\""));

        _host.AiWorks = true;
        if (closeWhenItFails)
            start = await _host.OpenSignedInAsync(A, EmailA);
        else
            await start.RetryAsync();
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(["drei", "eins", "zwei"], await _host.TermsAsync(A));
    }

    [Fact]
    public async Task Going_on_without_starter_words_ends_the_start()
    {
        _host.AiWorks = false;
        var start = await _host.OpenSignedOutAsync();
        await start.ChooseLearningAsync("German");
        await start.StartAsync();
        await _host.RegisteredAsync(A, EmailA);
        await _host.SignInAsync(start, A, EmailA);
        await start.ContinueWithoutWordsAsync();
        Assert.Equal(StartStep.Done, start.State.Step);
        Assert.Equal(StartStep.Done, (await _host.OpenSignedInAsync(A, EmailA)).State.Step);
        Assert.Equal(1, _host.AiCalls);
    }

    [Fact]
    public async Task A_list_nobody_reviewed_skips_its_screen_and_the_explaining_language_sets_the_apps()
    {
        _host.ListsReviewed = false;
        _host.DeviceLanguage = "ko-KR";
        var start = await _host.OpenSignedOutAsync();
        Assert.Equal(("English", "Korean"), (start.State.Learning, start.State.ExplainIn));
        await start.ChooseLearningAsync("Korean");
        Assert.Equal(("Korean", "English"), (start.State.Learning, start.State.ExplainIn));
        await start.ChooseExplainInAsync("French");
        await start.StartAsync();
        Assert.Equal((StartStep.Account, null), (start.State.Step, start.State.Words));
        await _host.RegisteredAsync(A, EmailA);
        await _host.SignInAsync(start, A, EmailA);
        // The pack is in English, so French gets its words from the AI; the app has no French.
        Assert.Equal(1, _host.AiCalls);
        Assert.Equal(["French|English"], await _host.RowsAsync(A, "SELECT \"NativeLanguage\", \"DisplayLanguage\" FROM \"UserProfile\""));
    }
}
