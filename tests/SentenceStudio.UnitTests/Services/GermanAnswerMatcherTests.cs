using FluentAssertions;
using SentenceStudio.Shared.Models;
using SentenceStudio.Shared.Services;

namespace SentenceStudio.UnitTests.Services;

public sealed class GermanAnswerMatcherTests
{
    private static FuzzyMatchResult Grade(string typed, string word, string? language = "German", params string[] others) =>
        VocabQuizSourcePolicy.EvaluateAnswer("Text", typed, word, language, others);

    [Theory]
    [InlineData("die Hund", "der Hund")]
    [InlineData("das Hund", "der Hund")]
    [InlineData("den Hund", "der Hund")]
    [InlineData("eine Hund", "der Hund")]
    [InlineData("der", "der Hund")]
    [InlineData("die", "die Katze")]
    [InlineData("sehen", "gehen")]
    [InlineData("machen", "lachen")]
    [InlineData("schon", "schön")]
    [InlineData("konnen", "können")]
    [InlineData("kennen", "können")]
    [InlineData("schiessen", "schließen")]
    [InlineData("Ofen", "offen")]
    [InlineData("gehe", "gehen")]
    [InlineData("die Aufnahme", "die Ausnahme")]
    [InlineData("die Katzen", "die Katze")]
    [InlineData("machten", "machen")]
    [InlineData("verlieben", "verlieren")]
    [InlineData("die Kirche", "die Kirsche")]
    [InlineData("reisen", "reißen")]
    [InlineData("die Geschwintigkeit", "die Geschwindigkeit")]
    [InlineData("ging", "gehen, ging, gegangen")]
    [InlineData("die Hunde", "der Hund, die Hunde")]
    [InlineData("der", "Hund, der")]
    [InlineData("die Hund", "Hund, der")]
    [InlineData("die Eier", "das Ei, die Eier")]
    [InlineData("besser", "gut, besser, am besten")]
    [InlineData("die Rate", "die Ratte")]
    [InlineData("die Hüte", "die Hütte")]
    [InlineData("jdn", "jdn. anrufen")]
    [InlineData("auf", "warten auf")]
    [InlineData("Morgen", "Guten Morgen")]
    [InlineData("die Haus/Wohnung", "das Haus")]
    public void AnotherWordTheWrongGenderAndAChangedEnding_AreMisses(string typed, string word) => Grade(typed, word).IsCorrect.Should().BeFalse();

    [Theory]
    [InlineData("der Hund", "der Hund")]
    [InlineData("Der hund!", "der Hund")]
    [InlineData("gehen", "gehen")]
    [InlineData("die Straße", "die Straße")]
    [InlineData("der Hund", "Hund")]
    [InlineData("sich freuen", "freuen")]
    [InlineData("gehen, ging, gegangen", "gehen, ging, gegangen")]
    [InlineData("der/die Angestellte", "der/die Angestellte")]
    public void TheWordItself_IsRight_WithNothingToAdd(string typed, string word)
    {
        Grade(typed, word).IsCorrect.Should().BeTrue();
        Grade(typed, word).CompleteForm.Should().BeNull();
    }

    [Theory]
    [InlineData("Hund", "der Hund")]
    [InlineData("ein Hund", "der Hund")]
    [InlineData("eine Katze", "die Katze")]
    [InlineData("freuen", "sich freuen")]
    [InlineData("schoen", "schön")]
    [InlineData("die Strasse", "die Straße")]
    [InlineData("das Fahrad", "das Fahrrad")]
    [InlineData("komen", "kommen")]
    [InlineData("die Geshcwindigkeit", "die Geschwindigkeit")]
    [InlineData("Sonnabend", "Samstag, Sonnabend")]
    [InlineData("super", "toll, super")]
    [InlineData("anschauen", "ansehen, anschauen")]
    [InlineData("das Fernsehgerät", "der Fernseher, das Fernsehgerät")]
    [InlineData("anrufen", "jdn. anrufen")]
    [InlineData("kaufen", "etw. kaufen")]
    [InlineData("warten", "warten auf")]
    [InlineData("der Hund", "Hund, der")]
    [InlineData("gut", "gut, besser, am besten")]
    [InlineData("gehen", "gehen, ging, ist gegangen")]
    [InlineData("die E Mail", "die E-Mail")]
    [InlineData("radfahren", "Rad fahren")]
    [InlineData("die Lehrerin", "die Lehrerin, die Lehrerinnen")]
    [InlineData("der Hund", "der Hund, -e")]
    [InlineData("verlieren", "verlieren, verlor, verloren")]
    [InlineData("gehen", "gehen, ging, gegangen")]
    [InlineData("der Hund", "der Hund, die Hunde")]
    [InlineData("der Angestellte", "der/die Angestellte")]
    [InlineData("die Angestellte", "der/die Angestellte")]
    [InlineData("Samstag", "Samstag/Sonnabend")]
    [InlineData("nehmen", "nehmen (ein Foto)")]
    public void AMissingArticleAndASlip_AreRight_AndTheFullFormIsShown(string typed, string word)
    {
        Grade(typed, word).IsCorrect.Should().BeTrue();
        if (word.Contains('('))
            return;
        Grade(typed, word).CompleteForm.Should().Be(word);
    }

    [Fact]
    public void AWordTheLearnerHas_IsNoSlip()
    {
        Grade("die Roben", "die Robben").IsCorrect.Should().BeTrue();
        Grade("die Roben", "die Robben", "German", "die Roben").IsCorrect.Should().BeFalse();
        Grade("die Masse", "die Maße").IsCorrect.Should().BeTrue();
        Grade("die Masse", "die Maße", "German", "die Masse").IsCorrect.Should().BeFalse();
    }

    [Theory]
    [InlineData("Hund", "der Hund", false)]
    [InlineData("ein Hund", "der Hund", false)]
    [InlineData("der Hund", "der Hund", true)]
    [InlineData("schoen", "schön", true)]
    [InlineData("gehen", "gehen, ging, gegangen", true)]
    [InlineData("der Angestellte", "der/die Angestellte", true)]
    [InlineData("das Fahrad", "das Fahrrad", false)]
    [InlineData("der Hund", "Hund", true)]
    public void AfterAMiss_ItIsWrittenWithItsArticle_AndWithoutASlip(string typed, string word, bool right) =>
        GermanAnswerMatcher.IsWrittenRight(typed, word).Should().Be(right);

    // Korean, and a meaning typed in the learner's own language, are graded as before.
    [Theory]
    [InlineData("Korean")]
    [InlineData(null)]
    [InlineData("Spanish")]
    public void OnlyGermanIsGradedThisWay(string? language)
    {
        foreach (var (typed, word) in new[] { ("celcius", "Celsius"), ("take", "to take (a photo)"), ("cloudy", "to get cloudy"),
            ("맛있어요", "맛있다"), ("공부하다", "공부하다"), ("좋아하디", "좋아하다"), ("먹다", "마시다"), ("구름", "구름이 끼다") })
            Grade(typed, word, language, "맛있어요").Should().BeEquivalentTo(FuzzyMatcher.Evaluate(typed, word));
    }

    [Theory]
    [InlineData("Ich stehe jeden Tag um sieben Uhr auf.", "aufstehen", "stehe auf", true)]
    [InlineData("Ich stehe um sieben auf und trinke Kaffee.", "aufstehen", "stehe ... auf", true)]
    [InlineData("Gestern stand ich spät auf.", "aufstehen", "stand auf", true)]
    [InlineData("Ich kaufe Brot und Milch ein.", "einkaufen", "kaufe ein", true)]
    [InlineData("Ich lerne dich morgen kennen.", "kennenlernen", "lerne kennen", true)]
    [InlineData("Er läuft im Park herum.", "herumlaufen", "läuft herum", true)]
    [InlineData("Ich fange morgen an zu arbeiten.", "anfangen", "fange an", true)]
    [InlineData("Ich lese das Buch durch.", "durchlesen", "lese durch", true)]
    [InlineData("Wir setzen das Gespräch morgen fort.", "fortsetzen", "setzen fort", true)]
    [InlineData("Ich rufe dich morgen an.", "anrufen (+ Akk.)", "rufe an", true)]
    [InlineData("Ich rufe dich morgen an.", "anrufen, rief an, angerufen", "rufe an", true)]
    [InlineData("Ich stehe früher auf als mein Bruder.", "aufstehen", "stehe auf", true)]
    [InlineData("Ich freue mich sehr.", "sich freuen", "freue mich", true)]
    [InlineData("Ich lege das Buch auf den Tisch.", "aufstehen", "stehe auf", false)]
    [InlineData("Ich gehe nach Hause.", "aufstehen", "stehe auf", false)]
    public void AVerbThatComesApart_IsFoundInTheSentence(string sentence, string verb, string form, bool used)
    {
        var word = new VocabularyWord { TargetLanguageTerm = verb, Language = "German" };
        VocabQuizSentenceUsagePolicy.HasVerifiedTargetUse(sentence, word, "German", form).Should().Be(used);
        if (verb == "aufstehen")
            VocabQuizSentenceUsagePolicy.HasVerifiedTargetUse(sentence, word, "Korean", form).Should().BeFalse("only German is read this way");
    }

    [Fact]
    public void ANounWithItsArticle_IsFoundInTheAnalysis()
    {
        var grade = new GradeResponse { VocabularyAnalysis = [new() { UsedForm = "Hunde", DictionaryForm = "Hund", UsageCorrect = true }] };
        VocabQuizSentenceUsagePolicy.GetTargetWordAnalysis(grade, new() { TargetLanguageTerm = "der Hund", Language = "German" }).Should().NotBeNull();
        VocabQuizSentenceUsagePolicy.GetTargetWordAnalysis(grade, new() { TargetLanguageTerm = "der Hund, die Hunde", Language = "German" }).Should().NotBeNull();
        VocabQuizSentenceUsagePolicy.GetTargetWordAnalysis(grade, new() { TargetLanguageTerm = "der Hund" }, "German").Should().NotBeNull("the word has no language of its own");
        VocabQuizSentenceUsagePolicy.GetTargetWordAnalysis(grade, new() { TargetLanguageTerm = "der Hund", Language = "Dutch" }, "German").Should().BeNull();
        grade.VocabularyAnalysis = [new() { UsedForm = "essen", DictionaryForm = "essen", UsageCorrect = true }];
        VocabQuizSentenceUsagePolicy.GetTargetWordAnalysis(grade, new() { TargetLanguageTerm = "das Essen", Language = "German" }).Should().BeNull("that is the verb");
    }
}
