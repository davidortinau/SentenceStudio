using System.Text.RegularExpressions;
using System.Xml.Linq;
using FluentAssertions;

namespace SentenceStudio.UnitTests.Resources;

/// <summary>
/// A key whose name has no prefix is in <c>AppResources</c> only while some source names it.
/// </summary>
/// <remarks>
/// <para>
/// The MauiReactor pages read several hundred keys by plain names (<c>SelectStatus</c>,
/// <c>Storyteller</c>, <c>VoiceYunaDesc</c>). The pages went, the keys stayed, and each was
/// translated and reviewed for nothing. Issue 407 removed the 375 that no source named.
/// </para>
/// <para>
/// The rule is narrow on purpose. Every key the code builds at run time starts with a prefix
/// that has an underscore (<c>Coach_Route_</c>, <c>Import_PreviewDuplicate_</c>,
/// <c>VocabWordEdit_</c>), so a key without an underscore can only be read by its full name,
/// written out as a literal. A key with an underscore is not judged here.
/// </para>
/// <para>
/// Being named is weaker than being read: <c>"Title"</c> is a column name in a migration and
/// that keeps the key <c>Title</c>. The test cannot tell the two apart, so it only catches a
/// key that nothing names at all.
/// </para>
/// </remarks>
public class ResourceUnreadKeyTests
{
    private static readonly string[] SourceExtensions =
        [".cs", ".razor", ".xaml", ".json", ".js", ".kt", ".swift"];

    private static readonly string[] SkippedDirectories = ["bin", "obj", "node_modules"];

    // The characters a key without a prefix is made of, between two quotes of either kind.
    // The quotes are looked at and not consumed, so a stray apostrophe before a literal
    // cannot take that literal's opening quote.
    private static readonly Regex QuotedName =
        new("""(?<=["'])[A-Za-z0-9 .]{1,80}(?=["'])""", RegexOptions.Compiled);

    [Fact]
    public void A_key_with_no_prefix_is_named_by_some_source()
    {
        var root = RepositoryRoot();
        var strings = Path.Combine(root, "src", "SentenceStudio.Shared", "Resources", "Strings");

        var keys = XDocument.Load(Path.Combine(strings, "AppResources.resx")).Root!
            .Elements("data")
            .Select(data => data.Attribute("name")?.Value)
            .Where(name => name is not null && !name.Contains('_'))
            .Select(name => name!)
            .ToHashSet(StringComparer.Ordinal);

        keys.Should().NotBeEmpty("the file still holds keys with no prefix, such as Save");

        var unread = new HashSet<string>(keys, StringComparer.Ordinal);
        foreach (var file in SourceFiles(Path.Combine(root, "src"), strings))
        {
            foreach (Match literal in QuotedName.Matches(File.ReadAllText(file)))
            {
                unread.Remove(literal.Value);
            }

            if (unread.Count == 0)
            {
                break;
            }
        }

        unread.OrderBy(key => key, StringComparer.Ordinal).Should().BeEmpty(
            "no source under src names these keys, and a key with no underscore cannot be built "
            + "at run time: remove each from AppResources.resx and AppResources.ko.resx, or "
            + "name it where it is read");
    }

    private static IEnumerable<string> SourceFiles(string directory, string resourceDirectory)
    {
        if (string.Equals(directory, resourceDirectory, StringComparison.Ordinal))
        {
            // The .resx files and the generated accessors name every key.
            yield break;
        }

        foreach (var file in Directory.EnumerateFiles(directory))
        {
            if (SourceExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
            {
                yield return file;
            }
        }

        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            if (SkippedDirectories.Contains(Path.GetFileName(child), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            foreach (var file in SourceFiles(child, resourceDirectory))
            {
                yield return file;
            }
        }
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null
            && !Directory.Exists(Path.Combine(directory.FullName, "src", "SentenceStudio.Shared")))
        {
            directory = directory.Parent;
        }

        directory.Should().NotBeNull("the test runs from inside the repository");

        return directory!.FullName;
    }
}
