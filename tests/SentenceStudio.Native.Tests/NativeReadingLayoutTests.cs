using System.Diagnostics;
using System.Text;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The transcript structure Reading shows: sections, speakers' lines and paragraphs, each
/// sentence with its place in the stored transcript.
/// </summary>
public sealed class NativeReadingLayoutTests
{
    private const string Dialogue =
        "##Scene 1 · At the café\n"
        + "민지: 저기요, 혹시 이 카메라 주인이세요?\n"
        + "준호: 아, 네! 제 거예요. 정말 감사합니다.\n"
        + "민지: 의자 밑에 있었어요.\n"
        + "\n"
        + "## Scene 2\n"
        + "준호: 그럼 같이 한 장 찍을까요?";

    [Fact]
    public void Dialogue_BecomesSectionsAndSpeakersLinesWithNoRawMarkers()
    {
        var layout = NativeReadingLayout.Parse(Dialogue);

        Assert.Equal(
            [
                (NativeReadingBlockKind.Section, "Scene 1 · At the café", 0),
                (NativeReadingBlockKind.Dialogue, "민지", 1),
                (NativeReadingBlockKind.Dialogue, "준호", 3),
                (NativeReadingBlockKind.Dialogue, "민지", 1),
                (NativeReadingBlockKind.Section, "Scene 2", 0),
                (NativeReadingBlockKind.Dialogue, "준호", 1),
            ],
            layout.Blocks.Select(block => (block.Kind, block.Label, block.SentenceCount)));
        Assert.Equal(
            ["저기요, 혹시 이 카메라 주인이세요?", "아, 네!", "제 거예요.", "정말 감사합니다.",
                "의자 밑에 있었어요.", "그럼 같이 한 장 찍을까요?"],
            layout.Sentences.Select(sentence => sentence.Text));
        Assert.DoesNotContain(layout.Sentences, sentence => sentence.Text.Contains('#') || sentence.Text.Contains(':'));
        // A speaker's line is one unit, however many sentences it holds.
        Assert.Equal(4, layout.Units.Length);
        Assert.Equal([0, 1, 1, 1, 2, 3], layout.Sentences.Select(sentence => sentence.Unit));
        Assert.Equal(3, layout.Units[1].SentenceCount);
        // The audio speaks the name, so the line's unit starts at it.
        Assert.Equal(Dialogue.IndexOf("준호:", StringComparison.Ordinal), layout.Units[1].Start);
        Assert.All(layout.Sentences, sentence => Assert.Equal(sentence.Text, Dialogue[sentence.Start..sentence.End]));
    }

    [Fact]
    public void Prose_KeepsBlankLineParagraphsJoinsALineBreakAndIndentsAQuotedLine()
    {
        const string transcript =
            "저는 매일 아침\n30분씩 걷기로 했어요. 그런데 솔직히 말하면 귀찮아요.\n"
            + "\n"
            + "“오늘 하루쯤은 쉬어도 괜찮겠지?”\n"
            + "\r\n"
            + "이런 생각이 들면 저는 그냥 쉬어요.\n";

        var layout = NativeReadingLayout.Parse(transcript);

        Assert.Equal(3, layout.Blocks.Length);
        Assert.All(layout.Blocks, block => Assert.Equal(NativeReadingBlockKind.Paragraph, block.Kind));
        Assert.Equal([2, 1, 1], layout.Blocks.Select(block => block.SentenceCount));
        Assert.Equal([false, true, false], layout.Blocks.Select(block => block.IsQuote));
        Assert.Equal("저는 매일 아침 30분씩 걷기로 했어요.", layout.Sentences[0].Text);
        Assert.Equal("“오늘 하루쯤은 쉬어도 괜찮겠지?”", layout.Sentences[2].Text);
        // In prose every sentence is a unit.
        Assert.Equal(4, layout.Units.Length);
        Assert.Equal([0, 1, 2, 3], layout.Sentences.Select(sentence => sentence.Unit));
        Assert.Equal(transcript.IndexOf("그런데", StringComparison.Ordinal), layout.Units[1].Start);
    }

    [Fact]
    public void TextWithNoMarkers_IsGroupedIntoParagraphs()
    {
        var transcript = string.Join(' ', Enumerable.Range(1, 10).Select(number => $"문장 {number}번이에요."));

        var layout = NativeReadingLayout.Parse(transcript + "\n\n");

        Assert.Equal([4, 4, 2], layout.Blocks.Select(block => block.SentenceCount));
        Assert.Equal([0, 4, 8], layout.Blocks.Select(block => block.FirstSentence));
        Assert.Equal([0, 0, 0, 0, 1, 1, 1, 1, 2, 2], layout.Sentences.Select(sentence => sentence.Block));
        Assert.Equal([0, 0, 0, 0, 1, 1, 1, 1, 2, 2], layout.Units.Select(unit => unit.Block));
        Assert.Equal(10, layout.Units.Length);
    }

    [Fact]
    public void LongSentences_CloseAGroupedParagraphEarly()
    {
        var sentence = new string('가', 200) + ".";
        var layout = NativeReadingLayout.Parse(string.Join(' ', Enumerable.Repeat(sentence, 6)));

        Assert.Equal([2, 2, 2], layout.Blocks.Select(block => block.SentenceCount));
    }

    [Fact]
    public void AColonLabelInProse_IsNotASpeaker()
    {
        var layout = NativeReadingLayout.Parse("오늘의 주제: 새해 계획\n3:30에 만나요. 주소는 http://example.com 이에요.");

        var block = Assert.Single(layout.Blocks);
        Assert.Equal(NativeReadingBlockKind.Paragraph, block.Kind);
        Assert.Equal("오늘의 주제: 새해 계획 3:30에 만나요.", layout.Sentences[0].Text);
        Assert.Equal("주소는 http://example.com 이에요.", layout.Sentences[1].Text);
    }

    [Fact]
    public void ASpeakerWithOneLine_IsASpeakerOnceTheTextIsDialogue()
    {
        var layout = NativeReadingLayout.Parse("민지: 주문할게요.\r\n점원: 네, 말씀하세요.\r\n민지: 커피 주세요.");

        Assert.Equal(["민지", "점원", "민지"], layout.Blocks.Select(block => block.Label));
        Assert.Equal(["주문할게요.", "네, 말씀하세요.", "커피 주세요."], layout.Sentences.Select(sentence => sentence.Text));
    }

    [Fact]
    public void SentenceMarks_KeepNumbersRunsAndClosingQuotesTogether()
    {
        var layout = NativeReadingLayout.Parse("값은 3.5예요. 정말?! 네... \"좋아요.\" 끝");

        Assert.Equal(["값은 3.5예요.", "정말?!", "네...", "\"좋아요.\"", "끝"],
            layout.Sentences.Select(sentence => sentence.Text));
    }

    [Theory]
    [InlineData("민지: 안녕", true, 2, 4)]
    [InlineData("Min Ji：안녕", true, 6, 7)]
    [InlineData("3:30에 만나요", false, 0, 0)]
    [InlineData("오전 9:00 수업", false, 0, 0)]
    [InlineData("At 3:30 we left", false, 0, 0)]
    [InlineData("학생2: 네", true, 3, 5)]
    [InlineData("http://example.com", false, 0, 0)]
    [InlineData("안녕하세요", false, 0, 0)]
    [InlineData("이 문장은 너무 길어서 이름이 아니에요: 네", false, 0, 0)]
    public void TrySpeaker_TakesAShortNameBeforeAColon(string line, bool expected, int nameLength, int textStart)
    {
        Assert.Equal(expected, NativeReadingLayout.TrySpeaker(line, out var name, out var text));
        Assert.Equal(nameLength, name);
        Assert.Equal(textStart, text);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n\r\n ")]
    [InlineData("##\n\n")]
    public void NoText_IsAnEmptyLayout(string? transcript)
    {
        var layout = NativeReadingLayout.Parse(transcript);

        Assert.Empty(layout.Blocks);
        Assert.Empty(layout.Sentences);
        Assert.Empty(layout.Units);
    }

    [Fact]
    public void AVeryLongTranscript_ParsesInOnePass()
    {
        // About a million characters: some two hundred times the longest transcript the speech
        // service accepts. A parse that rescanned the text per sentence would take minutes.
        var text = new StringBuilder();
        for (var index = 0; index < 20_000; index++)
            text.Append(index % 50 == 0 ? "\n\n" : " ").Append("저는 매일 아침 삼십 분씩 걷기로 했어요. 그런데 솔직히 귀찮아요!");
        var transcript = text.ToString();
        NativeReadingLayout.Parse(Dialogue);

        var watch = Stopwatch.StartNew();
        var layout = NativeReadingLayout.Parse(transcript);
        watch.Stop();

        Assert.Equal(40_000, layout.Sentences.Length);
        Assert.Equal(400, layout.Blocks.Length);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Parsing took {watch.Elapsed.TotalMilliseconds:F0} ms.");
    }
}
