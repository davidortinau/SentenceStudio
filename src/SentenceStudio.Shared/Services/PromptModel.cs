using System.Collections;
using Scriban;
using Scriban.Runtime;
using SentenceStudio.Shared.Models;

namespace SentenceStudio.Services;

/// <summary>
/// The values a Scriban prompt template reads, as data rather than a .NET object Scriban reads by
/// reflection. <c>Template.Render(object)</c> imports its model by reflection, which NativeAOT and
/// trimming can break (a property the trimmer removed renders empty); rendering through a
/// <see cref="TemplateContext"/> over a <see cref="ScriptObject"/> holds no reflection
/// (docs/nativeaot-phase5.md). Keys go through Scriban's own renamer, so a name reads in the template
/// as it did when Scriban imported an anonymous object (<c>TargetLanguage</c> as <c>target_language</c>).
/// </summary>
/// <remarks>
/// A value is a string, a number, a bool, an enum or date (rendered as text), null, a nested
/// <see cref="PromptModel"/>, or a sequence of those. Anything else is refused when it is added,
/// so a .NET object never reaches the template to be read by reflection.
/// </remarks>
public sealed class PromptModel
{
    private readonly ScriptObject _values = new();

    public object? this[string name]
    {
        set => Add(name, value);
    }

    private void Add(string name, object? value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        _values.SetValue(StandardMemberRenamer.Rename(name), ToScript(value, name), readOnly: false);
    }

    /// <summary>A word as the vocabulary templates read it (<c>t.target_language_term</c>, <c>t.native_language_term</c>).</summary>
    public static PromptModel Word(VocabularyWord word)
    {
        ArgumentNullException.ThrowIfNull(word);
        return new PromptModel
        {
            ["native_language_term"] = word.NativeLanguageTerm,
            ["target_language_term"] = word.TargetLanguageTerm,
        };
    }

    /// <summary>Words as the vocabulary templates read them.</summary>
    public static IReadOnlyList<PromptModel> Words(IEnumerable<VocabularyWord> words) =>
        words.Select(Word).ToList();

    public string Render(Template template)
    {
        ArgumentNullException.ThrowIfNull(template);
        return template.Render(Context());
    }

    /// <summary>
    /// Renders synchronously: prompts are short and call no async functions, and Scriban's async
    /// renderer awaits values through <c>dynamic</c>, which NativeAOT cannot compile.
    /// </summary>
    public Task<string> RenderAsync(Template template) => Task.FromResult(Render(template));

    private TemplateContext Context()
    {
        var context = new TemplateContext { MemberRenamer = StandardMemberRenamer.Default };
        context.PushGlobal(_values);
        return context;
    }

    private static object? ToScript(object? value, string name) => value switch
    {
        null => null,
        string or bool or char => value,
        byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal => value,
        Enum or DateTime or DateTimeOffset or DateOnly or TimeOnly or TimeSpan or Guid => value.ToString(),
        PromptModel model => model._values,
        IEnumerable sequence => ToArray(sequence, name),
        _ => throw new ArgumentException(
            $"Prompt value '{name}' is a {value.GetType().Name}; give the template data (a PromptModel), "
            + "not an object Scriban would read by reflection.", nameof(value)),
    };

    private static ScriptArray ToArray(IEnumerable sequence, string name)
    {
        var array = new ScriptArray();
        foreach (var item in sequence)
            array.Add(ToScript(item, name));
        return array;
    }
}

/// <summary>Renders a prompt template over a <see cref="PromptModel"/>, with no reflection.</summary>
public static class PromptTemplateExtensions
{
    public static string RenderPrompt(this Template template, PromptModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.Render(template);
    }

    public static Task<string> RenderPromptAsync(this Template template, PromptModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        return model.RenderAsync(template);
    }
}
