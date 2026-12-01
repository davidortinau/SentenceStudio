using FluentAssertions;
using Scriban;
using Scriban.Syntax;

namespace SentenceStudio.UnitTests.Services;

/// <summary>
/// Pins what the app needs from the Scriban package it restores (issue 426): the version is one
/// without the advisories NuGet warned about, and every prompt template the app ships still
/// parses and loops as before under it.
/// </summary>
public class ScribanTemplateTests
{
    private sealed class Account
    {
        public bool IsAdmin { get; private set; }
    }

    /// <summary>
    /// GHSA-7jvp-hj45-2f2m: through Scriban 7.2.1 a template could assign to a property of an
    /// object handed to it even when the setter is private, and the write stayed on the live
    /// object after the render.
    /// </summary>
    [Fact]
    public void ATemplate_CannotWriteAPropertyWhoseSetterIsPrivate()
    {
        var account = new Account();
        var template = Template.Parse("{{ account.is_admin = true }}");
        template.HasErrors.Should().BeFalse();

        try
        {
            template.Render(new { account });
        }
        catch (ScriptRuntimeException)
        {
            // Refusing the assignment with an error is as good as ignoring it.
        }

        account.IsAdmin.Should().BeFalse(
            "a template must not reach past a private setter on an object the app handed it");
    }

    /// <summary>
    /// Scriban 7.2.6 made nested loops share one iteration limit (1000 by default). The app's
    /// templates run several loops one after another over lists the services cap separately, so
    /// each of those loops must keep a limit of its own.
    /// </summary>
    [Fact]
    public void LoopsOneAfterAnother_EachKeepTheirOwnIterationLimit()
    {
        var items = Enumerable.Range(0, 600).ToArray();
        var template = Template.Parse(
            "{{ for a in first }}a{{ end }}{{ for b in second }}b{{ end }}{{ for c in third }}c{{ end }}");
        template.HasErrors.Should().BeFalse();

        var rendered = template.Render(new { first = items, second = items, third = items });

        rendered.Should().Be(new string('a', 600) + new string('b', 600) + new string('c', 600));
    }

    [Fact]
    public void EveryTemplateTheAppShips_Parses()
    {
        var templates = ShippedTemplates();
        templates.Should().NotBeEmpty("the prompt templates are under src/, beside the code that renders them");

        var failures = new List<string>();
        foreach (var path in templates)
        {
            var template = Template.Parse(File.ReadAllText(path), path);
            if (template.HasErrors)
            {
                failures.Add($"{Path.GetFileName(path)}: {string.Join("; ", template.Messages)}");
            }
        }

        failures.Should().BeEmpty();
    }

    private static List<string> ShippedTemplates()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Directory.Packages.props")))
        {
            root = root.Parent;
        }

        root.Should().NotBeNull("the tests run from inside the repository");

        var directories = new[]
        {
            Path.Combine(root!.FullName, "src", "SentenceStudio.AppLib", "Resources", "Raw"),
            Path.Combine(root.FullName, "src", "SentenceStudio.Workers", "Resources", "Raw"),
            Path.Combine(root.FullName, "src", "SentenceStudio.Shared", "Resources", "Prompts"),
        };

        return directories
            .Where(Directory.Exists)
            .SelectMany(directory => Directory.EnumerateFiles(directory, "*.scriban*"))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToList();
    }
}
