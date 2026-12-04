using System.Xml.Linq;
using FluentAssertions;

namespace SentenceStudio.UnitTests.Resources;

/// <summary>
/// Every English string has a Korean one and the other way round (AGENTS.md, Localization).
/// A key missing from AppResources.ko.resx shows English to a Korean learner.
/// </summary>
public class ResourceKoreanParityTests
{
    [Fact]
    public void Every_key_has_a_Korean_value_and_Korean_has_no_others()
    {
        var english = Values("AppResources.resx");
        var korean = Values("AppResources.ko.resx");

        english.Keys.Except(korean.Keys).Should().BeEmpty(
            "each key in AppResources.resx needs its Korean wording in AppResources.ko.resx");
        korean.Keys.Except(english.Keys).Should().BeEmpty(
            "a Korean key without an English one is never read");
        korean.Where(entry => english.ContainsKey(entry.Key) && !string.IsNullOrWhiteSpace(english[entry.Key])
                && string.IsNullOrWhiteSpace(entry.Value))
            .Select(entry => entry.Key)
            .Should().BeEmpty("an empty Korean value shows nothing where the English has words");
    }

    private static Dictionary<string, string> Values(string fileName) =>
        XDocument.Load(PathTo(fileName)).Root!
            .Elements("data")
            .Where(data => data.Attribute("name") is not null)
            .GroupBy(data => data.Attribute("name")!.Value, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.First().Element("value")?.Value ?? string.Empty,
                StringComparer.Ordinal);

    private static string PathTo(string fileName)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !Directory.Exists(Path.Combine(directory.FullName, "src", "SentenceStudio.Shared")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the test runs from inside the repository");

        return Path.Combine(
            directory!.FullName, "src", "SentenceStudio.Shared", "Resources", "Strings", fileName);
    }
}
