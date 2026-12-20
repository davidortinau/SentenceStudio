using System.Text.Json;

namespace SentenceStudio.Api.Tests.Startup;

/// <summary>
/// Pins the packages NuGet reported known advisories on (issue 653) at or above the first
/// version each advisory names as fixed. It reads what restore resolved, not the pins: most of
/// these arrive through another package, and a pin that nothing references changes nothing.
/// </summary>
public sealed class PatchedPackageVersionTests
{
    public static TheoryData<string, string, string> Floors => new()
    {
        // CoreSync.Http 0.1.129 asks for 2.5.187. 2.5.301 fixes eleven advisories
        // (GHSA-hv8m-jj95-wg3x and GHSA-vh6j-jc39-fggf are the high ones); 2.5.303 the twelfth.
        { "src/SentenceStudio.Api", "MessagePack", "2.5.303" },
        { "src/SentenceStudio.Data.Ef", "MessagePack", "2.5.303" },
        { "tests/SentenceStudio.Api.Tests", "MessagePack", "2.5.303" },
        // GHSA-v5pm-xwqc-g5wc, through Microsoft.AspNetCore.OpenApi.
        { "src/SentenceStudio.Api", "Microsoft.OpenApi", "2.7.5" },
        // GHSA-4625-4j76-fww9, GHSA-mr8r-92fq-pj8p, GHSA-q834-8qmm-v933.
        { "src/SentenceStudio.Api", "OpenTelemetry.Exporter.OpenTelemetryProtocol", "1.15.3" },
        { "src/SentenceStudio.ServiceDefaults", "OpenTelemetry.Exporter.OpenTelemetryProtocol", "1.15.3" },
        // GHSA-g94r-2vxg-569j.
        { "src/SentenceStudio.Api", "OpenTelemetry.Api", "1.15.3" },
        { "src/SentenceStudio.ServiceDefaults", "OpenTelemetry.Api", "1.15.3" },
        // Through Azure.Extensions.AspNetCore.DataProtection.Blobs and Keys. The API takes Data
        // Protection from the ASP.NET Core shared framework, so only a project without that
        // framework reference restores these as packages: this one.
        { "tests/SentenceStudio.Api.Tests", "System.Security.Cryptography.Xml", "10.0.13" },
        { "tests/SentenceStudio.Api.Tests", "System.Security.Cryptography.Pkcs", "10.0.13" },
    };

    [Theory]
    [MemberData(nameof(Floors))]
    public void Restore_resolves_a_version_without_the_known_advisories(
        string project, string package, string firstFixed)
    {
        var assetsPath = Path.Combine(RepositoryRoot(), project, "obj", "project.assets.json");
        Assert.True(File.Exists(assetsPath), $"No restore output at {assetsPath}");

        using var assets = JsonDocument.Parse(File.ReadAllText(assetsPath));
        var resolved = assets.RootElement.GetProperty("libraries").EnumerateObject()
            .Select(library => library.Name.Split('/'))
            .Where(parts => string.Equals(parts[0], package, StringComparison.OrdinalIgnoreCase))
            .Select(parts => parts[1])
            .ToArray();

        Assert.True(resolved.Length > 0,
            $"{project} no longer resolves {package}: take its row out of this test.");
        Assert.All(resolved, version => Assert.True(
            Version.Parse(version.Split('-')[0]) >= Version.Parse(firstFixed),
            $"{project} resolves {package} {version}; the first version without its known advisories is {firstFixed}."));
    }

    private static string RepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Directory.Packages.props")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Could not locate the repository root.");
    }
}
