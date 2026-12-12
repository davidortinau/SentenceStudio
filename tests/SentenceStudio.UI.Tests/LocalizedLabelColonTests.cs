using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace SentenceStudio.UI.Tests;

/// <summary>
/// A page that draws a localized label followed by its own colon reads "Label::" when the
/// resource value already ends in one. Some values keep their colon on purpose because the
/// native heads draw them as they are, so the page must not add a second.
/// </summary>
public sealed class LocalizedLabelColonTests
{
    private static readonly Regex LabelThenColon = new(
        @"@Localize\[""(?<key>[A-Za-z0-9_]+)""\]\s*[:：]", RegexOptions.Compiled);

    [Fact]
    public void Razor_pages_do_not_add_a_colon_after_a_label_that_already_ends_in_one()
    {
        var root = FindRepositoryRoot();
        var resources = Path.Combine(root, "src", "SentenceStudio.Shared", "Resources", "Strings");
        var values = new[] { "AppResources.resx", "AppResources.ko.resx" }
            .Select(file => (file, map: ReadValues(Path.Combine(resources, file))))
            .ToArray();

        var doubled = new List<string>();
        foreach (var page in Directory.EnumerateFiles(
                     Path.Combine(root, "src", "SentenceStudio.UI"), "*.razor", SearchOption.AllDirectories))
        {
            var lines = File.ReadAllLines(page);
            for (var i = 0; i < lines.Length; i++)
            {
                foreach (Match match in LabelThenColon.Matches(lines[i]))
                {
                    var key = match.Groups["key"].Value;
                    foreach (var (file, map) in values)
                    {
                        if (map.TryGetValue(key, out var value) && EndsWithColon(value))
                            doubled.Add($"{Path.GetRelativePath(root, page)}:{i + 1} {key} in {file}");
                    }
                }
            }
        }

        doubled.Should().BeEmpty("the page would draw the label with two colons");
    }

    private static bool EndsWithColon(string value) =>
        value.TrimEnd().EndsWith(':') || value.TrimEnd().EndsWith('：');

    private static Dictionary<string, string> ReadValues(string path) =>
        XDocument.Load(path).Root!.Elements("data")
            .ToDictionary(d => (string)d.Attribute("name")!, d => (string?)d.Element("value") ?? "");

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "AGENTS.md")))
            directory = directory.Parent;

        directory.Should().NotBeNull("the repository root should be locatable from the test output directory");
        return directory!.FullName;
    }
}
