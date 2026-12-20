using Scriban;
using SentenceStudio.Services;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.UnitTests.Services;

/// <summary>
/// Prompts render without reflection (NativeAOT): nested values must reach the template as
/// Scriban objects, not POCOs, or a trimmed app renders them empty.
/// </summary>
public class PromptModelTests
{
    [Fact]
    public async Task Renders_scalars_nested_models_and_word_lists()
    {
        var template = Template.Parse(
            "{{ native_language }}|{{ max_words }}|{{ scenario.persona_name }}|"
            + "{{ for t in terms }}{{ t.target_language_term }}={{ t.native_language_term }};{{ end }}"
            + "{{ for c in history }}{{ c.author }}:{{ c.text }};{{ end }}{{ if missing == null }}none{{ end }}");
        var model = new PromptModel
        {
            ["native_language"] = "English",
            ["max_words"] = 30,
            ["scenario"] = new PromptModel { ["persona_name"] = "민지" },
            ["terms"] = PromptModel.Words([
                new VocabularyWord { TargetLanguageTerm = "사과", NativeLanguageTerm = "apple" },
                new VocabularyWord { TargetLanguageTerm = "물", NativeLanguageTerm = "water" }]),
            ["history"] = new[] { new PromptModel { ["author"] = "me", ["text"] = "안녕" } },
            ["missing"] = null,
        };

        Assert.Equal("English|30|민지|사과=apple;물=water;me:안녕;none", model.Render(template));
        Assert.Equal(model.Render(template), await template.RenderPromptAsync(model));
    }

    [Fact]
    public void Refuses_a_plain_object_that_would_need_reflection()
    {
        var model = new PromptModel();
        Assert.Throws<ArgumentException>(() => model["word"] = new VocabularyWord());
    }
}
