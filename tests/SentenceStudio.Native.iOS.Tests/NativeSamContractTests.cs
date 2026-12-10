using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using SentenceStudio.Contracts.Coach;

namespace SentenceStudio.Native.iOS.Tests;

/// <summary>
/// Source contracts for the native iOS Sam head: SwiftUI-only presentation,
/// stable native.sam accessibility ids, and en/ko resources for every key the
/// view resolves (Coach_* are reused source keys; NativeSam_* are new).
/// </summary>
public sealed class NativeSamContractTests
{
    private static readonly string[] SamFiles =
    [
        "Features/Sam/SamView.cs",
        "App/ApplicationController.Sam.cs",
        "App/ApplicationScene.Sam.cs",
        "Features/Sam/SamSettingsView.cs",
        "Features/Sam/SamFloatingEntry.cs",
    ];

    [Fact]
    public void NewSamStringsNeverHardCodeTheCoachName()
    {
        foreach (var file in new[] { "AppResources.resx", "AppResources.ko.resx" })
        {
            var values = XDocument.Load(Path.Combine(ResourcesPath, file)).Descendants("data")
                .Where(entry => entry.Attribute("name")!.Value.StartsWith("NativeSam_", StringComparison.Ordinal))
                .Select(entry => entry.Element("value")!.Value)
                .ToArray();
            Assert.NotEmpty(values);
            Assert.All(values, value =>
            {
                Assert.DoesNotContain("Sam", value, StringComparison.Ordinal);
                Assert.DoesNotContain("쌤", value, StringComparison.Ordinal);
            });
        }
    }

    private static string Source(string relative) => File.ReadAllText(Path.Combine(HeadPath, relative));

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string ResourcesPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Shared/Resources/Strings"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
