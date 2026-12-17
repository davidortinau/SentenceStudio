using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SentenceStudio.Abstractions;
using SentenceStudio.Data;
using SentenceStudio.Models;
using SentenceStudio.Native.Adapters;
using SentenceStudio.Services.Progress;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// Reading as structured text: the passage in blocks, playback by line or sentence, speed and
/// line by line mode, translations asked for per block, and the word panel's context, stage,
/// "Hear it" and lookups, against real SQLite and the shared repositories.
/// </summary>
public sealed class NativeReadingStructureTests
{
    private const string Dialogue =
        "##Scene 1\n"
        + "민지: 저기요, 혹시 이 카메라 주인이세요?\n"
        + "준호: 아, 네! 제 거예요. 정말 감사합니다.\n"
        + "민지: 의자 밑에 있었어요.\n"
        + "\n"
        + "##Scene 2\n"
        + "준호: 그럼 같이 한 장 찍을까요?";

    private const string Prose =
        "자, 오늘은 새해 계획에 대해서 이야기해 볼게요. 여러분은 올해 어떤 계획을 세우셨어요?\n"
        + "\n"
        + "저는 매일 아침 걷기로 했어요. 그런데 솔직히 귀찮아요.\n"
        + "\n"
        + "“오늘 하루쯤은 쉬어도 괜찮겠지?”";

    /// <summary>The scratch audio speaks one transcript character every hundredth of a second.</summary>
    private static double TimeOf(string transcript, string text) =>
        transcript.IndexOf(text, StringComparison.Ordinal) * 0.01;

    [Fact]
    public async Task Dialogue_OpensAsSectionsAndSpeakersLinesWithTheHeadersCounts()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        using var reading = Presenter(fixture, new ScratchSpeech(), new ScratchPlayers());

        var state = await reading.OpenAsync(Launch(fixture));

        Assert.Equal(NativePhase.Ready, state.Phase);
        Assert.Equal(
            [NativeReadingBlockKind.Section, NativeReadingBlockKind.Dialogue, NativeReadingBlockKind.Dialogue,
                NativeReadingBlockKind.Dialogue, NativeReadingBlockKind.Section, NativeReadingBlockKind.Dialogue],
            state.Blocks.Select(block => block.Kind));
        Assert.Equal(["Scene 1", "민지", "준호", "민지", "Scene 2", "준호"], state.Blocks.Select(block => block.Label));
        Assert.True(state.HasDialogue);
        Assert.Equal(2, state.SectionCount);
        Assert.Equal(4, state.UnitCount);
        Assert.Equal(6, state.SentenceCount);
        Assert.Equal("— / 4", state.UnitCounter);
        Assert.Equal("Text", state.ResourceKind);
        Assert.Equal(1, state.VocabularyWordCount);
        Assert.Equal("EN", state.TranslationLanguageCode);
        Assert.All(state.Blocks, block => Assert.Null(block.Translation));

        // No marker is a word, and none is in a sentence's text; a head that draws the sentences
        // as one run still has the title and the name as plain text.
        var tokens = state.Sentences.SelectMany(sentence => sentence.Tokens).ToList();
        Assert.DoesNotContain(tokens, token => token.IsWord && (token.Text.Contains('#') || token.Text == "민지"));
        Assert.Equal("Scene 1 민지: ", state.Sentences[0].Tokens[0].Text);
        Assert.True(state.Sentences[0].Tokens[0].IsMarker);
        Assert.Equal(4, tokens.Count(token => token.IsMarker));
        Assert.Equal([1, 2, 2, 2, 3, 5], state.Sentences.Select(sentence => sentence.BlockIndex));
        Assert.Equal([0, 1, 1, 1, 2, 3], state.Sentences.Select(sentence => sentence.UnitIndex));
    }

    [Fact]
    public async Task Playback_FollowsTheSpeakersLineAndPlaysFromAName()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var players = new ScratchPlayers();
        using var reading = Presenter(fixture, new ScratchSpeech(), players);
        await reading.OpenAsync(Launch(fixture));
        await reading.AudioTask;
        var player = players.Player!;

        // The second speaker's name: his line plays from the spoken name.
        var state = await reading.PlayFromBlockAsync(2);
        Assert.True(state.IsPlaying);
        Assert.Equal(1, state.CurrentUnitIndex);
        Assert.Equal(1, state.CurrentSentenceIndex);
        Assert.Equal("2 / 4", state.UnitCounter);
        Assert.Equal(TimeOf(Dialogue, "준호: 아"), player.Position, 3);
        Assert.Equal(state.Sentences[1].Tokens.First(token => token.IsWord).AccessibilityId, state.CurrentUnitAnchorId);

        // Further into the same line the line is still the one current unit; the sentence moves.
        player.Position = TimeOf(Dialogue, "정말 감사합니다") + 0.02;
        state = await WaitForAsync(reading, current => current.CurrentSentenceIndex == 3);
        Assert.Equal(1, state.CurrentUnitIndex);

        // While the section title is spoken, nothing is current.
        player.Position = TimeOf(Dialogue, "##Scene 2") + 0.02;
        state = await WaitForAsync(reading, current => current.CurrentUnitIndex == -1);
        Assert.Equal(-1, state.CurrentSentenceIndex);
        Assert.Null(state.CurrentUnitAnchorId);
        // The player's count stays on the line before the title.
        Assert.Equal("2 / 4", state.UnitCounter);

        player.Position = TimeOf(Dialogue, "그럼 같이") + 0.02;
        state = await WaitForAsync(reading, current => current.CurrentUnitIndex == 3);

        // Previous and Next step by line.
        state = await reading.PreviousSentenceAsync();
        Assert.Equal(2, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Dialogue, "민지: 의자"), player.Position, 3);
        state = await reading.NextSentenceAsync();
        Assert.Equal(3, state.CurrentUnitIndex);
        Assert.Equal(3, (await reading.NextSentenceAsync()).CurrentUnitIndex);

        // A section has nothing to play.
        var before = player.Position;
        await reading.PlayFromBlockAsync(0);
        Assert.Equal(before, player.Position);
    }

    [Fact]
    public async Task WhileASectionTitleIsSpoken_TheCommandsStepFromTheLineBeforeIt()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var players = new ScratchPlayers();
        using var reading = Presenter(fixture, new ScratchSpeech(), players);
        await reading.OpenAsync(Launch(fixture));
        await reading.AudioTask;
        var player = players.Player!;

        async Task<NativeReadingState> ReachTheTitleAsync()
        {
            await reading.PlayFromBlockAsync(3);
            // The tick that follows a seek decides nothing; the next one is the title's.
            player.Position = TimeOf(Dialogue, "민지: 의자") + 0.03;
            await Task.Delay(150);
            player.Position = TimeOf(Dialogue, "##Scene 2") + 0.02;
            return await WaitForAsync(reading, current => current.CurrentUnitIndex == -1);
        }

        // Next goes to the first line of the section, not to the top of the text.
        Assert.True((await ReachTheTitleAsync()).IsPlaying);
        var state = await reading.NextSentenceAsync();
        Assert.Equal(3, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Dialogue, "준호: 그럼"), player.Position, 3);

        // Previous says the line before the title again.
        await ReachTheTitleAsync();
        state = await reading.PreviousSentenceAsync();
        Assert.Equal(2, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Dialogue, "민지: 의자"), player.Position, 3);

        // Pause, then Play: on with the section's first line.
        await ReachTheTitleAsync();
        Assert.False((await reading.TogglePlaybackAsync()).IsPlaying);
        state = await reading.TogglePlaybackAsync();
        Assert.True(state.IsPlaying);
        Assert.Equal(3, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Dialogue, "준호: 그럼"), player.Position, 3);
    }

    [Fact]
    public async Task Prose_StepsBySentenceAndAParagraphPlaysFromItsFirst()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Prose, "계획에");
        var players = new ScratchPlayers();
        using var reading = Presenter(fixture, new ScratchSpeech(), players);
        var state = await reading.OpenAsync(Launch(fixture));
        await reading.AudioTask;

        Assert.False(state.HasDialogue);
        Assert.Equal([2, 2, 1], state.Blocks.Select(block => block.SentenceCount));
        Assert.Equal([false, false, true], state.Blocks.Select(block => block.IsQuote));
        Assert.Equal(5, state.UnitCount);

        state = await reading.PlayFromBlockAsync(1);
        Assert.Equal(2, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Prose, "저는 매일"), players.Player!.Position, 3);
        state = await reading.NextSentenceAsync();
        Assert.Equal(3, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Prose, "그런데"), players.Player.Position, 3);
        // The existing double tap on a word still plays from its sentence.
        state = await reading.JumpToSentenceAsync(4);
        Assert.Equal(4, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Prose, "“오늘"), players.Player.Position, 3);
    }

    [Fact]
    public async Task LineByLine_PausesAfterEachLine_PlayGoesOnAndPreviousSaysItAgain()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var players = new ScratchPlayers();
        using var reading = Presenter(fixture, new ScratchSpeech(), players);
        await reading.OpenAsync(Launch(fixture));
        await reading.AudioTask;
        var player = players.Player!;

        var state = await reading.SetPlaybackModeAsync(NativeReadingPlaybackMode.LineByLine);
        Assert.Equal(NativeReadingPlaybackMode.LineByLine, state.PlaybackMode);
        Assert.True(fixture.Preferences.Get(NativeReadingPresenter.LineByLineKey, false));

        state = await reading.TogglePlaybackAsync();
        Assert.True(state.IsPlaying);
        Assert.Equal(0, state.CurrentUnitIndex);

        // The first line has been said: playback stops in the pause after it, on that line.
        player.Position = TimeOf(Dialogue, "주인이세요?") + 0.07;
        state = await WaitForAsync(reading, current => !current.IsPlaying);
        Assert.False(player.IsPlaying);
        Assert.Equal(0, state.CurrentUnitIndex);

        // Play goes on to the next line.
        state = await reading.TogglePlaybackAsync();
        Assert.True(state.IsPlaying);
        Assert.Equal(1, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Dialogue, "준호: 아"), player.Position, 3);

        player.Position = TimeOf(Dialogue, "감사합니다.") + 0.07;
        state = await WaitForAsync(reading, current => !current.IsPlaying);
        Assert.Equal(1, state.CurrentUnitIndex);

        // Previous says the line again.
        state = await reading.PreviousSentenceAsync();
        Assert.True(state.IsPlaying);
        Assert.Equal(1, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Dialogue, "준호: 아"), player.Position, 3);

        // Continuous again: the line's end no longer stops it.
        await reading.SetPlaybackModeAsync(NativeReadingPlaybackMode.Continuous);
        player.Position = TimeOf(Dialogue, "민지: 의자") + 0.02;
        state = await WaitForAsync(reading, current => current.CurrentUnitIndex == 2);
        Assert.True(state.IsPlaying);
        Assert.False(fixture.Preferences.Get(NativeReadingPresenter.LineByLineKey, true));
    }

    [Fact]
    public async Task ALineThatEndedLineByLine_IsFollowedByTheNextAfterTheModeChanges()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var players = new ScratchPlayers();
        using var reading = Presenter(fixture, new ScratchSpeech(), players);
        await reading.OpenAsync(Launch(fixture));
        await reading.AudioTask;
        var player = players.Player!;
        await reading.SetPlaybackModeAsync(NativeReadingPlaybackMode.LineByLine);
        await reading.TogglePlaybackAsync();
        player.Position = TimeOf(Dialogue, "주인이세요?") + 0.07;
        await WaitForAsync(reading, current => !current.IsPlaying);

        await reading.SetPlaybackModeAsync(NativeReadingPlaybackMode.Continuous);
        var state = await reading.TogglePlaybackAsync();

        Assert.True(state.IsPlaying);
        Assert.Equal(1, state.CurrentUnitIndex);
        Assert.Equal(TimeOf(Dialogue, "준호: 아"), player.Position, 3);
    }

    [Fact]
    public async Task Speed_IsAppliedToThePlayerWhenItLoadsAndWhenItChanges()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Prose, "계획에");
        fixture.Preferences.Set(NativeReadingPresenter.PlaybackSpeedKey, 0.75f);
        var players = new ScratchPlayers();
        using var reading = Presenter(fixture, new ScratchSpeech(), players);
        await reading.OpenAsync(Launch(fixture));
        await reading.AudioTask;

        Assert.Equal(0.75, players.Player!.Rate);
        Assert.Equal(1.5f, (await reading.SetPlaybackSpeedAsync(1.5f)).PlaybackSpeed);
        Assert.Equal(1.5, players.Player.Rate);
        await reading.TogglePlaybackAsync();
        Assert.Equal(1.5, players.Player.Rate);
    }

    [Fact]
    public async Task TextSize_StepsWithinItsRangeAndIsRemembered()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Prose, "계획에");
        fixture.Preferences.Set(NativeReadingPresenter.FontSizeKey, 38.0);
        using var reading = Presenter(fixture, new ScratchSpeech(), new ScratchPlayers());
        var state = await reading.OpenAsync(Launch(fixture));

        Assert.True(state.CanStepFontUp);
        state = await reading.StepFontSizeAsync(1);
        Assert.Equal(40, state.FontSize);
        Assert.False(state.CanStepFontUp);
        Assert.Equal(40, (await reading.StepFontSizeAsync(1)).FontSize);
        Assert.Equal(38, (await reading.StepFontSizeAsync(-1)).FontSize);
        Assert.Equal(38.0, fixture.Preferences.Get(NativeReadingPresenter.FontSizeKey, 0.0));
    }

    [Fact]
    public async Task Translations_AreAskedForWhenShown_KeptForTheVisit_AndTheHeaderShowsOrHidesAll()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var ai = new ScratchAi();
        using var reading = Presenter(fixture, new ScratchSpeech(), new ScratchPlayers(), ai);
        await reading.OpenAsync(Launch(fixture));

        // One line's own toggle asks for that line only, all its sentences in one request.
        var state = await reading.ToggleBlockTranslationAsync(2);
        Assert.Equal(new NativeReadingTranslation(NativeReadingTranslationStatus.Shown,
            "EN[아, 네!] EN[제 거예요.] EN[정말 감사합니다.]"), state.Blocks[2].Translation);
        Assert.Equal(1, ai.Translations);
        Assert.Equal(NativeSliceFixture.UserA, ai.Owner);
        Assert.Contains("Korean sentences into English", ai.LastPrompt);
        Assert.DoesNotContain("준호", ai.LastPrompt);
        Assert.False(state.AllTranslationsShown);

        // Hidden and shown again: no second request.
        state = await reading.ToggleBlockTranslationAsync(2);
        Assert.Null(state.Blocks[2].Translation);
        state = await reading.ToggleBlockTranslationAsync(2);
        Assert.Equal(NativeReadingTranslationStatus.Shown, state.Blocks[2].Translation?.Status);
        Assert.Equal(1, ai.Translations);

        // The header control shows them all, asking only for what is missing.
        state = await reading.ToggleAllTranslationsAsync();
        Assert.True(state.AllTranslationsShown);
        Assert.Equal(2, ai.Translations);
        Assert.DoesNotContain("제 거예요.", ai.LastPrompt);
        Assert.All(state.Blocks.Where(block => block.CanTranslate),
            block => Assert.Equal(NativeReadingTranslationStatus.Shown, block.Translation?.Status));
        Assert.All(state.Blocks.Where(block => !block.CanTranslate), block => Assert.Null(block.Translation));

        // And hides them all.
        state = await reading.ToggleAllTranslationsAsync();
        Assert.False(state.AllTranslationsShown);
        Assert.All(state.Blocks, block => Assert.Null(block.Translation));
        // A section has nothing to translate.
        Assert.Null((await reading.ToggleBlockTranslationAsync(0)).Blocks[0].Translation);
        Assert.Equal(2, ai.Translations);
    }

    [Fact]
    public async Task ATranslationThatFails_SaysSoUnderItsLineAndIsAskedForAgain()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var ai = new ScratchAi { Throws = true };
        using var reading = Presenter(fixture, new ScratchSpeech(), new ScratchPlayers(), ai);
        await reading.OpenAsync(Launch(fixture));

        var state = await reading.ToggleBlockTranslationAsync(1);
        Assert.Equal(NativeReadingTranslationStatus.Failed, state.Blocks[1].Translation?.Status);
        Assert.Equal(NativePhase.Ready, state.Phase);

        ai.Throws = false;
        await reading.ToggleBlockTranslationAsync(1);
        state = await reading.ToggleBlockTranslationAsync(1);
        Assert.Equal(new NativeReadingTranslation(NativeReadingTranslationStatus.Shown,
            "EN[저기요, 혹시 이 카메라 주인이세요?]"), state.Blocks[1].Translation);

        // A reply that leaves a sentence out is a failure for that line, not half a translation.
        ai.Drop = "제 거예요.";
        state = await reading.ToggleBlockTranslationAsync(2);
        Assert.Equal(NativeReadingTranslationStatus.Failed, state.Blocks[2].Translation?.Status);
    }

    [Fact]
    public async Task ALineIsLoadingWhileItsTranslationIsAskedFor()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var ai = new ScratchAi();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ai.Gates.Enqueue(gate);
        using var reading = Presenter(fixture, new ScratchSpeech(), new ScratchPlayers(), ai);
        await reading.OpenAsync(Launch(fixture));

        var pending = reading.ToggleBlockTranslationAsync(3);
        var state = await WaitForAsync(reading,
            current => current.Blocks[3].Translation?.Status == NativeReadingTranslationStatus.Loading);
        // A second tap while it is asked for hides it and asks for nothing more.
        Assert.Null((await reading.ToggleBlockTranslationAsync(3)).Blocks[3].Translation);
        gate.SetResult(true);
        state = await pending;

        Assert.Null(state.Blocks[3].Translation);
        Assert.Equal(1, ai.Translations);
        // It arrived all the same, so showing it again needs no request.
        Assert.Equal(NativeReadingTranslationStatus.Shown,
            (await reading.ToggleBlockTranslationAsync(3)).Blocks[3].Translation?.Status);
        Assert.Equal(1, ai.Translations);
    }

    [Fact]
    public async Task WordPanel_ShowsTheSentenceItsTranslationTheStageAndTheVisitsLookups()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var ai = new ScratchAi { Definition = "looked up" };
        using var reading = Presenter(fixture, new ScratchSpeech(), new ScratchPlayers(), ai);
        var state = await reading.OpenAsync(Launch(fixture));
        var words = state.Sentences.SelectMany(sentence => sentence.Tokens).Where(token => token.IsWord).ToList();
        var owned = words.Single(token => token.IsVocabulary);

        // A word that is the learner's, never practised.
        state = await reading.TapWordAsync(owned.Id);
        var panel = state.WordPanel!;
        Assert.Equal(("카메라", "camera"), (panel.Word, panel.Definition));
        Assert.Equal(owned.Id, panel.TokenId);
        Assert.Equal("저기요, 혹시 이 카메라 주인이세요?", panel.Context);
        Assert.Equal(string.Empty, panel.ContextTranslation);
        Assert.Equal(VocabularyStage.New, panel.Stage);
        Assert.True(panel.CanHear);
        Assert.Equal(0, ai.Lookups);

        // Its sentence's translation appears once that line's has been asked for.
        state = await reading.ToggleBlockTranslationAsync(1);
        Assert.Equal("EN[저기요, 혹시 이 카메라 주인이세요?]", state.WordPanel!.ContextTranslation);

        // Practised but not Known: Learning.
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            db.VocabularyProgresses.Add(new VocabularyProgress
            {
                Id = "reading-structure-progress", UserId = NativeSliceFixture.UserA,
                VocabularyWordId = WordId, TotalAttempts = 3, MasteryScore = 0.2f,
            });
            await db.SaveChangesAsync();
        }
        state = await reading.TapWordAsync(owned.Id);
        Assert.Equal(VocabularyStage.Learning, state.WordPanel!.Stage);

        // Five more words looked up: the list keeps the newest four, newest first.
        var others = words.Where(token => !token.IsVocabulary).Select(token => token.Id).Take(5).ToList();
        foreach (var id in others)
            state = await reading.TapWordAsync(id);
        Assert.Equal(5, ai.Lookups);
        Assert.Equal(NativeReadingPresenter.MaximumLookups, state.Lookups.Length);
        Assert.Equal(words.Where(token => !token.IsVocabulary).Take(5).Reverse().Take(4).Select(token => token.Text),
            state.Lookups.Select(lookup => lookup.Word));
        Assert.All(state.Lookups, lookup => Assert.Equal("looked up", lookup.Definition));

        // Choosing one shows it again without looking it up again.
        state = await reading.SelectLookupAsync(3);
        Assert.Equal(state.Lookups[3].Word, state.WordPanel!.Word);
        Assert.Equal("looked up", state.WordPanel.Definition);
        Assert.Equal(others[1], state.WordPanel.TokenId);
        Assert.Equal(5, ai.Lookups);
        state = await reading.CloseWordPanelAsync();
        Assert.Null(state.WordPanel);
        Assert.Equal(4, state.Lookups.Length);
    }

    [Fact]
    public async Task HearIt_PlaysTheWordInThePassagesLanguageAndStopsThePassageForIt()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var players = new ScratchPlayers();
        using var reading = Presenter(fixture, new ScratchSpeech(), players);
        var state = await reading.OpenAsync(Launch(fixture));
        await reading.AudioTask;
        var owned = state.Sentences.SelectMany(sentence => sentence.Tokens).Single(token => token.IsVocabulary);

        // No word chosen: nothing to say.
        await reading.HearWordAsync();
        Assert.Empty(fixture.Media.Played);

        await reading.TapWordAsync(owned.Id);
        await reading.TogglePlaybackAsync();
        state = await reading.HearWordAsync();

        Assert.Equal([("카메라", "Korean")], fixture.Media.Played);
        Assert.False(state.IsPlaying);
        Assert.False(players.Player!.IsPlaying);
        Assert.False(state.WordPanel!.IsSpeaking);
        Assert.Null(state.Notice);

        fixture.Media.PlaySucceeds = false;
        state = await reading.HearWordAsync();
        Assert.Equal(NativeReadingText.CouldNotPlayWord, state.Notice?.Key);
        Assert.False(state.WordPanel!.IsSpeaking);
    }

    [Fact]
    public async Task AnotherOwnersTranslationRequest_IsRefusedWithoutACall()
    {
        using var fixture = new NativeSliceFixture();
        await SeedAsync(fixture, Dialogue, "카메라");
        var ai = new ScratchAi();
        using var reading = Presenter(fixture, new ScratchSpeech(), new ScratchPlayers(), ai);
        await reading.OpenAsync(Launch(fixture));

        fixture.Activate(NativeSliceFixture.UserB);
        var state = await reading.ToggleBlockTranslationAsync(1);

        Assert.Equal(NativePhase.Blocked, state.Phase);
        Assert.Equal(0, ai.Translations);
        Assert.Equal(NativePhase.Blocked, (await reading.ToggleAllTranslationsAsync()).Phase);
        Assert.Equal(NativePhase.Blocked, (await reading.HearWordAsync()).Phase);
        Assert.Empty(fixture.Media.Played);
    }

    [Theory]
    [InlineData("English", "EN")]
    [InlineData(" Korean ", "KO")]
    [InlineData("Spanish", "ES")]
    [InlineData(null, "EN")]
    [InlineData("Klingon", "EN")]
    public void LanguageCode_IsTheShortLabelOfTheLearnersLanguage(string? language, string expected) =>
        Assert.Equal(expected, NativeReadingPresenter.LanguageCode(language));

    [Fact]
    public void Timing_FindsTheUnitByTime_AndAbsorbsACharacterTheAudioLacks()
    {
        const string transcript = "민지: 안녕하세요.\r\n\r\n##끝\r\n준호: 네,  안녕하세요! 반가워요.\r\n민지: 네.";
        var layout = NativeReadingLayout.Parse(transcript);
        // The speech service returned no carriage returns and one space for two.
        var spoken = transcript.Replace("\r", string.Empty).Replace("  ", " ");
        var characters = NativeReadingAudioSource.ToCharacters(
            spoken.Select((character, index) => (character.ToString(), index * 0.01, index * 0.01 + 0.01)));
        double Spoken(string text) => spoken.IndexOf(text, StringComparison.Ordinal) * 0.01;

        var timing = NativeReadingTiming.Build(layout, transcript, characters);

        Assert.Equal(3, timing.UnitCount);
        Assert.Equal(0, timing.StartOf(0), 3);
        Assert.Equal(Spoken("준호:"), timing.StartOf(1), 3);
        Assert.Equal(Spoken("반가워요.") + 0.05, timing.EndOf(1), 3);
        Assert.Equal(Spoken("민지: 네"), timing.StartOf(2), 3);
        Assert.Equal(-1, timing.UnitAt(-1));
        Assert.Equal(0, timing.UnitAt(0.05));
        Assert.Equal(-1, timing.UnitAt(Spoken("##끝") + 0.01));
        Assert.Equal(1, timing.UnitAt(Spoken("안녕하세요!")));
        Assert.Equal(2, timing.UnitAt(999));
        Assert.Equal(2, timing.SentenceAt(Spoken("반가워요")));
    }

    [Fact]
    public void Timing_ALineThatIsOnlyAName_LastsUntilTheNextLine()
    {
        const string transcript = "민지: 안녕하세요.\n준호:\n민지: 네.\n준호: 좋아요.";
        var layout = NativeReadingLayout.Parse(transcript);
        var characters = NativeReadingAudioSource.ToCharacters(
            transcript.Select((character, index) => (character.ToString(), index * 0.01, index * 0.01 + 0.01)));

        var timing = NativeReadingTiming.Build(layout, transcript, characters);

        Assert.Equal(4, timing.UnitCount);
        Assert.Equal(transcript.IndexOf("준호:", StringComparison.Ordinal) * 0.01, timing.StartOf(1), 3);
        Assert.Equal(timing.StartOf(2), timing.EndOf(1), 3);
    }

    [Fact]
    public void Timing_FindsItsPlaceAgainAfterSpeechTheTranscriptLacks()
    {
        const string transcript = "민지: 안녕하세요.\n준호: 네, 반가워요.\n민지: 저도요.";
        var layout = NativeReadingLayout.Parse(transcript);
        // The audio says a sentence between the first two lines that this transcript does not have.
        const string extra = " 오늘 날씨 참 좋다 그치 ";
        var cut = transcript.IndexOf("준호:", StringComparison.Ordinal);
        var spoken = transcript[..cut] + extra + transcript[cut..];
        var characters = NativeReadingAudioSource.ToCharacters(
            spoken.Select((character, index) => (character.ToString(), index * 0.01, index * 0.01 + 0.01)));

        var timing = NativeReadingTiming.Build(layout, transcript, characters);

        Assert.Equal(spoken.IndexOf("준호:", StringComparison.Ordinal) * 0.01, timing.StartOf(1), 3);
        Assert.Equal(spoken.LastIndexOf("민지:", StringComparison.Ordinal) * 0.01, timing.StartOf(2), 3);
        Assert.Equal(2, timing.UnitAt(999));
    }

    [Fact]
    public void Timing_AudioWithoutCharacterTimes_FollowsNothing()
    {
        var layout = NativeReadingLayout.Parse(Dialogue);

        var timing = NativeReadingTiming.Build(layout, Dialogue, []);

        Assert.False(timing.HasTimes);
        Assert.Equal(4, timing.UnitCount);
        Assert.Equal(-1, timing.UnitAt(3));
        Assert.Equal(-1, timing.SentenceAt(3));
        Assert.Equal(0, timing.StartOf(2));
    }

    private const string WordId = "reading-structure-word";

    private static async Task SeedAsync(NativeSliceFixture fixture, string transcript, string ownedTerm)
    {
        const string owner = NativeSliceFixture.UserA;
        await fixture.SeedAsync(owner, wordCount: 0);
        using (var scope = fixture.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var resource = await db.LearningResources.SingleAsync(item => item.Id == fixture.ResourceId(owner));
            resource.Title = "A camera under the chair";
            resource.MediaType = "Text";
            resource.Language = "Korean";
            resource.Transcript = transcript;
            db.VocabularyWords.Add(new VocabularyWord
            {
                Id = WordId, TargetLanguageTerm = ownedTerm, NativeLanguageTerm = "camera",
                Language = "Korean", UserProfileId = owner,
            });
            db.ResourceVocabularyMappings.Add(new ResourceVocabularyMapping
            {
                Id = "reading-structure-mapping", ResourceId = resource.Id, VocabularyWordId = WordId,
            });
            await db.SaveChangesAsync();
        }
        Assert.Equal(NativePhase.Ready,
            (await fixture.Auth.SignInAsync(NativeSliceFixture.EmailA, "fixture-password")).Phase);
    }

    private static NativeReadingPresenter Presenter(NativeSliceFixture fixture,
        INativeReadingAudioSource audio, IAudioPlayerFactory players, IOwnerBoundNativeAiGateway? ai = null) =>
        ActivatorUtilities.CreateInstance<NativeReadingPresenter>(fixture.Provider,
            audio, players, ai ?? new ScratchAi());

    private static NativeActivityLaunch Launch(NativeSliceFixture fixture) =>
        new(NativeActivityCatalog.Reading, NativeSliceFixture.UserA, new DateOnly(2026, 12, 16), null,
            [fixture.ResourceId(NativeSliceFixture.UserA)], null, [], false,
            fixture.ResourceId(NativeSliceFixture.UserA), PlanActivityType.Reading);

    /// <summary>The audio's progress arrives on a timer; waits until the presenter has seen it.</summary>
    private static async Task<NativeReadingState> WaitForAsync(
        NativeReadingPresenter reading, Func<NativeReadingState, bool> reached)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            var state = reading.State;
            if (reached(state))
                return state;
            await Task.Delay(10);
        }
        Assert.Fail($"The state was not reached: unit {reading.State.CurrentUnitIndex}, "
            + $"sentence {reading.State.CurrentSentenceIndex}, playing {reading.State.IsPlaying}.");
        return reading.State;
    }

    /// <summary>Word lookups answer with <see cref="Definition"/>; sentences come back as "EN[sentence]".</summary>
    private sealed class ScratchAi : IOwnerBoundNativeAiGateway
    {
        public string Definition { get; set; } = "meaning";
        public bool Throws { get; set; }
        /// <summary>A sentence the next translation replies leave out.</summary>
        public string? Drop { get; set; }
        public int Lookups { get; private set; }
        public int Translations { get; private set; }
        public string LastPrompt { get; private set; } = string.Empty;
        public string? Owner { get; private set; }
        public Queue<TaskCompletionSource<bool>> Gates { get; } = new();

        public async Task<T?> SendPromptAsync<T>(string owner, string prompt, CancellationToken cancellationToken)
        {
            Owner = owner;
            if (typeof(T) != typeof(BulkTranslationResponse))
            {
                Lookups++;
                return (T?)(object)Definition;
            }
            Translations++;
            LastPrompt = prompt;
            if (Gates.TryDequeue(out var gate))
                await gate.Task.WaitAsync(cancellationToken);
            if (Throws)
                throw new HttpRequestException("Synthetic translator offline.");
            var reply = new BulkTranslationResponse();
            foreach (var line in prompt.Split('\n'))
                if (line.StartsWith("- ", StringComparison.Ordinal) && line[2..].Trim() is var sentence && sentence != Drop)
                    reply.Translations.Add(new TranslationPair
                    {
                        TargetLanguageTerm = sentence, NativeLanguageTerm = $"EN[{sentence}]",
                    });
            return (T?)(object)reply;
        }
    }

    /// <summary>One transcript character every hundredth of a second.</summary>
    private sealed class ScratchSpeech : INativeReadingAudioSource
    {
        public Task<TimestampedAudio?> GetAsync(string owner, LearningResource resource, CancellationToken cancellationToken)
        {
            var transcript = resource.Transcript!;
            return Task.FromResult<TimestampedAudio?>(new TimestampedAudio
            {
                AudioData = [1, 2, 3],
                Characters = NativeReadingAudioSource.ToCharacters(transcript.Select(
                    (character, index) => (character.ToString(), index * 0.01, index * 0.01 + 0.01))),
                FullTranscript = transcript,
                Duration = transcript.Length * 0.01,
            });
        }
    }

    private sealed class ScratchPlayers : IAudioPlayerFactory
    {
        public ScratchPlayer? Player { get; private set; }
        public bool CanPlayLocally => true;

        public IUiAudioPlayer? CreatePlayer(Stream audioStream) => Player = new ScratchPlayer();
    }

    private sealed class ScratchPlayer : IUiAudioPlayer
    {
        private double _position;

        public event EventHandler? PlaybackEnded { add { } remove { } }
        public bool IsPlaying { get; private set; }
        public double Rate { get; private set; } = 1;
        public double Position
        {
            get => Volatile.Read(ref _position);
            set => Volatile.Write(ref _position, value);
        }
        public double CurrentPosition => Position;
        public double Duration => 60;
        public void Play() => IsPlaying = true;
        public void Pause() => IsPlaying = false;
        public void Stop() { IsPlaying = false; Position = 0; }
        public void Seek(double seconds) => Position = seconds;
        public bool TrySetPlaybackRate(double rate)
        {
            Rate = rate;
            return true;
        }
        public void Dispose() => IsPlaying = false;
    }
}
