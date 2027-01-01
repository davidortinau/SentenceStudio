using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeFontContractTests
{
    [Fact]
    public void PublicSourceFonts_AreRegisteredByExactBundlePath_WithTheirOflNotices()
    {
        var fonts = Path.Combine(HeadPath, "Resources", "Fonts");
        using var manifest = JsonDocument.Parse(File.ReadAllText(
            Path.Combine(fonts, "font-provenance.json")));
        var faces = manifest.RootElement.GetProperty("faces")
            .EnumerateArray().ToArray();
        var licenses = manifest.RootElement.GetProperty("licenses")
            .EnumerateArray().ToArray();

        using var infoReader = XmlReader.Create(
            new StringReader(File.ReadAllText(Path.Combine(HeadPath, "Info.plist"))),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var info = XDocument.Load(infoReader);
        var listed = info.Descendants("key")
            .Single(element => element.Value == "UIAppFonts")
            .ElementsAfterSelf().First().Elements("string")
            .Select(element => element.Value).Order().ToArray();
        Assert.Equal(faces.Select(face => face.GetProperty("file").GetString()!)
            .Order().ToArray(), listed);
        Assert.Equal(11, listed.Length);

        foreach (var face in faces)
        {
            var relative = face.GetProperty("file").GetString()!;
            var file = Path.Combine(HeadPath, "Resources",
                relative.Replace('/', Path.DirectorySeparatorChar));
            Assert.True(File.Exists(file), relative);
            Assert.Equal(face.GetProperty("sha256").GetString(),
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))
                    .ToLowerInvariant());
            Assert.False(string.IsNullOrWhiteSpace(
                face.GetProperty("postScriptName").GetString()));
        }

        Assert.Equal(5, licenses.Length);
        foreach (var license in licenses)
        {
            var relative = license.GetProperty("file").GetString()!;
            var file = Path.Combine(fonts, "Licenses", Path.GetFileName(relative));
            Assert.Contains("SIL OPEN FONT LICENSE Version 1.1",
                File.ReadAllText(file));
            Assert.Equal(license.GetProperty("sha256").GetString(),
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))
                    .ToLowerInvariant());
        }

        // The web's copies of Moeum's faces.
        foreach (var face in manifest.RootElement.GetProperty("webFaces").EnumerateArray())
            Assert.Equal(face.GetProperty("sha256").GetString(),
                Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(
                    Path.Combine(HeadPath, "..", face.GetProperty("file").GetString()!)))).ToLowerInvariant());

        var project = XDocument.Load(
            Path.Combine(HeadPath, "SentenceStudio.Native.iOS.csproj"));
        Assert.Contains(project.Descendants("BundleResource"), item =>
            item.Attribute("Include")?.Value == "Resources/Fonts/*.ttf"
            && item.Attribute("Link")?.Value == "Fonts/%(Filename)%(Extension)");
        Assert.DoesNotContain(project.Descendants("BundleResource"), item =>
            item.Attribute("Include")?.Value.Contains("Licenses/",
                StringComparison.Ordinal) == true);
    }

    [Fact]
    public void NeuchaWeight_ReachesHangulThroughTheCascadeList()
    {
        // KD-FONT-SKETCHY-WEIGHT: SwiftUI drops the weight on single-face Neucha, so a weighted
        // Neucha must carry the weighted Hangul face in a CTFont cascade list.
        var source = File.ReadAllText(Path.Combine(HeadPath, "Controls", "AppCompositions.cs"));
        Assert.Contains("? Font.CTFont(faceName, points, [fallback])", source);
        Assert.Contains("FontWeight.Bold => \"AppleSDGothicNeo-Bold\"", source);
        Assert.Contains("faceName != \"Neucha\" && !faceName.StartsWith(\"InstrumentSans-\"", source);
        foreach (var (face, korean) in new[] { ("BricolageGrotesque-ExtraBold", "ExtraBold"), ("InstrumentSans-Regular", "Regular"), ("InstrumentSans-Medium", "Medium"), ("InstrumentSans-SemiBold", "SemiBold"), ("InstrumentSans-Bold", "Bold") })
            Assert.Contains($"\"{face}\" => \"NotoSansKR-{korean}\"", source);
        Assert.Contains("e = e.Font(AppFont.Face(FontName, Size, Weight));", source);
        Assert.DoesNotContain("CustomFixedSize(FontName, Size)", source);
    }

    private static string HeadPath => Path.GetFullPath(Path.Combine(
        Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string CurrentFile([CallerFilePath] string path = "") => path;
}
