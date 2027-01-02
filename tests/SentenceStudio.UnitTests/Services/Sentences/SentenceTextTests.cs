using System.Globalization;
using SentenceStudio.Shared.Models;
using SentenceStudio.Resources.Strings;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.UnitTests.Services.Sentences;

/// <summary>What the activities that grade a sentence say about it.</summary>
public sealed class SentenceTextTests
{
    private static string Text(string key) => AppResources.ResourceManager.GetString(key, CultureInfo.GetCultureInfo("en")) ?? throw new KeyNotFoundException(key);

    private static readonly WritingText Writing = new(Text);
    private static readonly TranslationText Translation = new(Text);

    private static WrittenSentence Sentence(string wrote, string? corrected, string? recommended = null, double accuracy = 100, string? lookAt = null,
        string? isTrue = null, bool ofPicture = false, string? meaning = null) => WrittenSentence.Of(wrote, new GradeResponse
        {
            Accuracy = accuracy, Fluency = 85, CorrectedSentence = corrected, SentenceMeaning = "What it says.", LookAt = lookAt,
            TrueSentence = isTrue, TrueSentenceMeaning = isTrue is null ? null : "What is there.", AccuracyExplanation = "About accuracy.",
            GrammarNotes = new() { Explanation = "About grammar.", RecommendedTranslation = recommended! },
        }, meaning, ofPicture);

    [Fact]
    public void OneParticle_IsOneThingToChange_AndOnlyItIsMarked()
    {
        var said = Writing.Sentence.Feedback(Sentence("친구가 약속을 늦었어요", "친구가 약속에 늦었어요"), "Korean");
        Assert.Equal("One thing to change", said.Title);
        Assert.False(said.IsRight);
        Assert.Equal("About grammar.", said.Reason);
        Assert.Equal("Accuracy 100%, fluency 85%", said.Scores);
        Assert.Equal(["You wrote", "Corrected"], said.Lines.Select(line => line.Caption));
        Assert.Equal("을", string.Concat(said.Lines[0].Marked!.Value.SelectMany(word => word.Parts).Where(part => part.Differs).Select(part => part.Text)));
        Assert.Equal("에", string.Concat(said.Lines[1].Marked!.Value.SelectMany(word => word.Parts).Where(part => part.Differs).Select(part => part.Text)));
        Assert.Equal("What it says.", said.Lines[1].Meaning);
        Assert.Contains("Corrected: 친구가 약속에 늦었어요", said.Spoken);
    }

    [Theory]
    [InlineData("친구가 약속을 늦어요 어제", "친구가 약속에 늦었어요 어제", "A few things to change")]
    [InlineData("이", "이 문제는 어려워요", "A few things to change")]
    [InlineData("한국어를 배우고있어요", "한국어를 배우고 있어요", "One thing to change")]
    public void HowMuchThereIsToChange(string wrote, string corrected, string title) =>
        Assert.Equal(title, Writing.Sentence.Feedback(Sentence(wrote, corrected), "Korean").Title);

    [Fact]
    public void NothingToChange_ShowsTheSentenceOnce_AndAnotherWayOnlyWhenItDiffers()
    {
        var said = Writing.Sentence.Feedback(Sentence("이제 이 동네가 익숙해요", "이제 이 동네가 익숙해요", "이제 이 동네가 익숙해요."), "Korean");
        Assert.Equal(("Nothing to change", true), (said.Title, said.IsRight));
        Assert.Null(Assert.Single(said.Lines).Marked);
        said = Writing.Sentence.Feedback(Sentence("이제 이 동네가 익숙해요", "이제 이 동네가 익숙해요", "이제 이 동네에 익숙해요."), "Korean");
        Assert.Equal(["You wrote", "Another way to say it"], said.Lines.Select(line => line.Caption));
        Assert.True(said.Lines[1].Quiet);
    }

    [Theory]
    [InlineData("- Use 와 with people. - Mark the coffee: 커피를.", "• Use 와 with people.\n• Mark the coffee: 커피를.")]
    [InlineData("-고 joins two verbs - like this.", "-고 joins two verbs - like this.")]
    public void AListInTheReason_HasALineForEachPoint(string notes, string shown) => Assert.Equal(shown,
        WrittenSentence.Of("밥 먹었어요", new() { CorrectedSentence = "밥 먹었어요", Accuracy = 100, GrammarNotes = new() { Explanation = notes } }).Reason);

    [Fact]
    public void AnOlderServer_SendsNoCorrection_SoTheSuggestionIsShownWithNothingMarked()
    {
        var said = Writing.Sentence.Feedback(Sentence("친구가 약속을 늦었어요", null, "친구가 약속에 늦었어요."), "Korean");
        Assert.Equal("Compare the two", said.Title);
        Assert.Equal(["You wrote", "Suggested"], said.Lines.Select(line => line.Caption));
        Assert.All(said.Lines, line => Assert.Null(line.Marked));
        // Its recommendation is the learner's own sentence: that says there is nothing to change.
        Assert.Equal("Nothing to change", Writing.Sentence.Feedback(Sentence("친구가 약속에 늦었어요", null, "친구가 약속에 늦었어요."), "Korean").Title);
        Assert.Equal("Checked", Writing.Sentence.Feedback(Sentence("친구가 약속에 늦었어요", null, null), "Korean").Title);
    }

    [Fact]
    public void ASentenceGradedLow_IsNeverCalledRight()
    {
        var said = Writing.Sentence.Feedback(Sentence("저는 학생이에요", "저는 학생이에요", "저는 선생님이에요", accuracy: 30), "Korean");
        Assert.Equal(("Compare the two", false), (said.Title, said.IsRight));
        Assert.Equal("About accuracy.", said.Reason);
        Assert.Equal("저는 선생님이에요", said.Lines[1].Text);
    }

    [Fact]
    public void NotInThePicture_SaysTheLanguageIsRight_AndMarksWhatIsNotThere()
    {
        var said = new SceneText(Text).Sentence.Feedback(Sentence("여자가 커피를 마시고 있어요", "여자가 커피를 마시고 있어요", accuracy: 60, lookAt: "picture",
            isTrue: "여자가 책을 읽고 있어요", ofPicture: true), "Korean");
        Assert.Equal("Look at the picture again", said.Title);
        Assert.Equal("Your Korean is right. The picture shows something else.", said.Reason);
        Assert.Equal(["You wrote", "In the picture"], said.Lines.Select(line => line.Caption));
        Assert.Equal("What is there.", said.Lines[1].Meaning);
        // A sentence to correct comes first, whatever the grader says about the picture.
        Assert.Equal(SentenceVerdict.Change, Sentence("여자가 커피을 마시고 있어요", "여자가 커피를 마시고 있어요", lookAt: "picture", ofPicture: true).Verdict);
        Assert.Equal("About grammar.\nAbout accuracy.", Sentence("남자가 개를 산책하고 있어요", "남자가 개를 산책시키고 있어요", accuracy: 0, ofPicture: true).Reason);
        var listed = WrittenSentence.Of("개를 산책하고 있어요", new() { Accuracy = 40, CorrectedSentence = "개를 산책시키고 있어요", AccuracyExplanation = "- The dog is brown. - There is no cat." }, ofPicture: true);
        Assert.Equal("• The dog is brown.\n• There is no cat.", listed.Reason);
        Assert.Equal("You wrote 커피를 마시고", new SceneText(Text).Finish([Sentence("여자가 커피를 마시고 있어요", "여자가 커피를 마시고 있어요", lookAt: "picture",
            isTrue: "여자가 책을 읽고 있어요", ofPicture: true)]).Groups[0].Lines[0].Wrote);
        // Without a true sentence it still sends the learner back to the picture, and says why.
        said = new SceneText(Text).Sentence.Feedback(Sentence("비가 와요", "비가 와요", lookAt: "picture", ofPicture: true), "Korean");
        Assert.Equal((1, "Your Korean is right. About accuracy."), (said.Lines.Length, said.Reason));
        // Elsewhere there is no picture to look at.
        Assert.Equal(SentenceVerdict.Right, Sentence("비가 와요", "비가 와요", lookAt: "picture").Verdict);
    }

    [Fact]
    public void TheFinish_PutsCorrectedSentencesFirst_WithWhatStoodThere()
    {
        var finish = Writing.Finish([Sentence("도서관에서 책을 빌렸어요", "도서관에서 책을 빌렸어요"), Sentence("친구가 약속을 늦었어요", "친구가 약속에 늦었어요"), Sentence("이제 이 동네가 익숙해요", "이제 이 동네가 익숙해요")]);
        Assert.Equal(("Writing finished", "You wrote 3 sentences"), (finish.Label, finish.Title));
        Assert.Equal("2 were right as you wrote them. The correction was a particle: 에.", finish.Body);
        Assert.Equal("On average: accuracy 100%, fluency 85%", finish.Average);
        Assert.Equal(["Corrected", "Right as you wrote them"], finish.Groups.Select(group => group.Title));
        Assert.Equal("You wrote 약속을", Assert.Single(finish.Groups[0].Lines).Wrote);
        Assert.Equal(["도서관에서 책을 빌렸어요", "이제 이 동네가 익숙해요"], finish.Groups[1].Lines.Select(line => line.Text));
    }

    [Theory]
    [InlineData("어제 친구를 만나요", "어제 친구를 만났어요", "친구를 만났어요 is the one to remember.")]
    [InlineData("책이 좋아해요", "책을 좋아해요", "The correction was a particle: 을.")]
    // The same two endings also end a verb: nothing is said of a particle.
    [InlineData("제가 먹은 밥", "제가 먹는 밥", "먹는 밥 is the one to remember.")]
    public void WhatToRemember_IsAsItStandsInTheSentence(string wrote, string corrected, string expected) =>
        Assert.Equal(expected, Writing.Finish([Sentence(wrote, corrected)]).Body);

    [Fact]
    public void ATranslationThatSaysSomethingElse_IsComparedWithOneThatSaysIt()
    {
        const string asked = "I am walking in the park now.";
        var written = Sentence("나는 시장을 갔어요", "나는 시장에 갔어요", "나는 지금 공원에서 걷고 있어요.", accuracy: 0, meaning: asked);
        var said = Translation.Sentence.Feedback(written, "Korean");
        Assert.Equal("Compare the two", said.Title);
        Assert.Equal([("나는 시장을 갔어요", null), ("나는 지금 공원에서 걷고 있어요.", asked)], said.Lines.Select(line => (line.Text, line.Meaning)));
        var line = Assert.Single(Assert.Single(Translation.Finish([written]).Groups).Lines);
        Assert.Equal(("나는 지금 공원에서 걷고 있어요.", asked, "You wrote 나는 시장을 갔어요"), (line.Text, line.Meaning, line.Wrote));
        // A mistake that costs points but leaves it understood is still a correction.
        Assert.Equal(SentenceVerdict.Change, Sentence("약속을 늦었어요", "약속에 늦었어요", "약속에 늦었어요", accuracy: 60, meaning: "I was late.").Verdict);
    }

    [Fact]
    public void Translation_CountsWhatNeededNoChange()
    {
        var right = Sentence("책을 빌리고 싶어요", "책을 빌리고 싶어요", meaning: "I want to borrow a book.");
        var finish = Translation.Finish([Sentence("동네를 익숙해요", "동네가 익숙해요"), Sentence("약속을 늦었어요", "약속에 늦었어요"), right]);
        Assert.Equal("1 of 3 needed no change", finish.Title);
        Assert.Equal("Both corrections were particles: 가 and 에.", finish.Body);
        Assert.Equal("I want to borrow a book.", finish.Groups[^1].Lines[0].Meaning);
        Assert.Equal("None of them needed a change", Translation.Finish([right, right]).Title);
        Assert.Equal("1 sentence to learn from", Translation.Finish([Sentence("약속을 늦었어요", "약속에 늦었어요")]).Title);
        var none = Translation.Finish([]);
        Assert.Equal(("Nothing was checked this time", null, null, 0), (none.Title, none.Body, none.Average, none.Groups.Length));
    }

    [Fact]
    public void Marks_FollowTheSentences()
    {
        Assert.Equal([VocabQuizMark.Right, VocabQuizMark.Current, VocabQuizMark.Ahead], WritingText.Marks(1, writing: true).AsEnumerable());
        Assert.Equal([VocabQuizMark.Right, VocabQuizMark.Right, VocabQuizMark.Ahead], WritingText.Marks(2, writing: false).AsEnumerable());
        Assert.Equal(4, WritingText.Marks(3, writing: true).Length);
        Assert.Equal([VocabQuizMark.Right, VocabQuizMark.Ahead, VocabQuizMark.Current], TranslationText.Marks(3, 2, at => at == 0).AsEnumerable());
    }

    [Fact]
    public void Tiles_FollowTheLine_HoweverItWasWritten()
    {
        string[] tiles = ["않아요", "동네가", "이", "이"];
        Assert.Equal([false, true, true, false], TranslationTiles.Used(tiles, "이 동네가,", []).AsEnumerable());
        Assert.Equal([false, false, false, true], TranslationTiles.Used(tiles, "이", [3]).AsEnumerable());
        Assert.Equal("이 동네가", TranslationTiles.Tap(tiles, 1, "이 ", [2]).Line);
        Assert.Equal("이", TranslationTiles.Tap(tiles, 1, "이 동네가", [2, 1]).Line);
        // The last one goes out, and what else was typed stays.
        Assert.Equal("이 아직", TranslationTiles.Tap(tiles, 3, "이 아직 이", [2, 3]).Line);
        // Tapped, erased by hand and tapped again, it is still the one that is used.
        var (line, tapped) = TranslationTiles.Tap(tiles, 3, "", [3]);
        Assert.Equal([false, false, false, true], TranslationTiles.Used(tiles, line, tapped).AsEnumerable());
    }

    [Theory]
    [InlineData("단어를 봤어요.", null, true)]
    [InlineData("칼이 있어요.", null, false)]
    [InlineData("친구를 자주 만나요.", null, false)]
    [InlineData("동생을 도왔어요.", null, false)]
    [InlineData("Ich ging.", "gehen", false)]
    [InlineData("Ich sehe den Hund.", "Hund", false)]
    public void ASentenceWithNoneOfTheWordsOfferedSaysSo(string wrote, string? named, bool noneUsed)
    {
        GradeResponse grade = new() { CorrectedSentence = wrote, Accuracy = 100, GrammarNotes = new() { Explanation = "Natural." },
            VocabularyAnalysis = named is null ? [] : [new() { DictionaryForm = named }] };
        var sentence = WrittenSentence.Of(wrote, grade).Offered(["칼", "자주", "돕다", "gehen", "der Hund", " ", null], grade);

        Assert.Equal(noneUsed ? "칼, 자주, 돕다, gehen, der Hund" : "", string.Join(", ", sentence.NotUsed));
        Assert.Equal(noneUsed ? "Writing_NoneUsed\nNatural." : "Natural.", new SentenceText(key => key).Feedback(sentence, "Korean").Reason);
    }

    [Fact]
    public void WritingSaysWhereItsWordsAreFrom()
    {
        var text = new WritingText(key => key == "Writing_FromResource" ? "From {0}." : key);
        Assert.Equal("From Level 1. Writing_FromAllNew", text.From(new("Level 1", 4, 4)));
        Assert.Equal("From Level 1. Writing_FromSomeNew", text.From(new("Level 1", 4, 1)));
        Assert.Equal("From Level 1. Writing_PracticedBefore", text.From(new("Level 1", 4, 0)));
        Assert.Equal("Writing_FromPicked", text.From(new(null, 4, 0)));
        Assert.Equal("Writing_FromPlan Writing_FromAllNew", text.From(new(null, 4, 4, Plan: true)));
        Assert.Equal("Writing_FromPlanMixed", text.From(new(null, 4, 2, Plan: true)));
        Assert.Equal("Writing_PracticedToday", text.From(new(null, 4, 0, Plan: true, Today: true)));
        Assert.Null(text.From(new("Level 1", 0, 0)));
    }
}
