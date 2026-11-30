using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using FluentAssertions;

namespace SentenceStudio.UnitTests.Resources;

/// <summary>
/// <c>AppResources.Designer.cs</c> is generated into the source tree and tracked, so it reaches
/// the build from two places: the SDK's default <c>**/*.cs</c> glob, and the resource generator,
/// whose <c>StronglyTypedFileName</c> output <c>CoreResGen</c> adds to <c>Compile</c>. Given both,
/// the compiler prints warning CS2002 ("specified multiple times") on every build of
/// <c>SentenceStudio.Shared</c> (issue 410), and a warning that is always there hides new ones.
/// </summary>
/// <remarks>
/// This asks MSBuild itself for the <c>Compile</c> items as they stand after resource
/// generation, which is what the compiler is given. It runs the <c>ResGen</c> target only (no
/// compile, no build of the referenced projects) in the configuration this test was built in,
/// so it reuses the resources the test run's own build has just generated.
/// </remarks>
public class GeneratedResourceCompileItemTests
{
    private const string DesignerFile = "AppResources.Designer.cs";

#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif

    [Fact]
    public void AppResourcesDesigner_ReachesTheCompilerOnce_AfterResourceGeneration()
    {
        var repoRoot = FindRepoRoot();
        var project = Path.Combine(
            repoRoot, "src", "SentenceStudio.Shared", "SentenceStudio.Shared.csproj");
        var designer = Path.Combine(
            repoRoot, "src", "SentenceStudio.Shared", "Resources", "Strings", DesignerFile);

        var compileItems = CompileItemsAfterResourceGeneration(project);

        var designerItems = compileItems
            .Where(fullPath => string.Equals(
                Path.GetFullPath(fullPath), designer, StringComparison.OrdinalIgnoreCase))
            .ToList();

        designerItems.Should().ContainSingle(
            "the compiler prints warning CS2002 when {0} is given to it more than once, and it "
            + "must still be given to it once",
            DesignerFile);

        compileItems
            .Where(fullPath => Path.GetFileName(fullPath) == DesignerFile)
            .Should().ContainSingle(
                "a second copy of the generated class anywhere else would define AppResources twice");
    }

    private static List<string> CompileItemsAfterResourceGeneration(string project)
    {
        var resultFile = Path.Combine(Path.GetTempPath(), $"compile-items-{Guid.NewGuid():N}.json");
        var startInfo = new ProcessStartInfo
        {
            FileName = DotNetHost(),
            WorkingDirectory = Path.GetDirectoryName(project)!,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        // One process and no reusable nodes: a worker node that outlives the build keeps this
        // test's output pipes open, and a read to their end then never returns. The items go to a
        // file for the same reason.
        foreach (var argument in new[]
                 {
                     "msbuild", project,
                     "-nologo",
                     "-m:1",
                     "-nodeReuse:false",
                     "-p:TargetFramework=net10.0",
                     "-p:IncludeMobileTargets=false",
                     $"-p:Configuration={Configuration}",
                     "-p:BuildProjectReferences=false",
                     "-t:ResGen",
                     "-getItem:Compile",
                     $"-getResultOutputFile:{resultFile}",
                 })
        {
            startInfo.ArgumentList.Add(argument);
        }

        startInfo.Environment["MSBUILDDISABLENODEREUSE"] = "1";

        // `dotnet test` hands its own MSBuild locations to this process. The child resolves its
        // own from the repository, as a build from a shell does.
        foreach (var inherited in new[] { "MSBuildSDKsPath", "MSBuildExtensionsPath", "MSBUILD_EXE_PATH" })
        {
            startInfo.Environment.Remove(inherited);
        }

        try
        {
            var output = new System.Text.StringBuilder();
            using var process = new Process { StartInfo = startInfo };
            process.OutputDataReceived += (_, e) => AppendLine(output, e.Data);
            process.ErrorDataReceived += (_, e) => AppendLine(output, e.Data);
            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            // The bounded wait returns when the process exits, whether or not its pipes closed.
            if (!process.WaitForExit(TimeSpan.FromMinutes(2)))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException(
                    "dotnet msbuild -t:ResGen did not finish in 2 minutes. Output:\n" + Snapshot(output));
            }

            process.ExitCode.Should().Be(
                0,
                "dotnet msbuild -t:ResGen must succeed to list the Compile items. Output:\n{0}",
                Snapshot(output));

            using var json = JsonDocument.Parse(File.ReadAllText(resultFile));
            return json.RootElement
                .GetProperty("Items")
                .GetProperty("Compile")
                .EnumerateArray()
                .Select(item => item.GetProperty("FullPath").GetString()!)
                .ToList();
        }
        finally
        {
            File.Delete(resultFile);
        }
    }

    private static void AppendLine(System.Text.StringBuilder output, string? line)
    {
        if (line is null)
        {
            return;
        }

        lock (output)
        {
            output.AppendLine(line);
        }
    }

    private static string Snapshot(System.Text.StringBuilder output)
    {
        lock (output)
        {
            return output.ToString();
        }
    }

    private static string DotNetHost()
    {
        var fromBuild = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
        if (!string.IsNullOrEmpty(fromBuild) && File.Exists(fromBuild))
        {
            return fromBuild;
        }

        var current = Environment.ProcessPath;
        if (current is not null
            && Path.GetFileNameWithoutExtension(current).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            return current;
        }

        return "dotnet";
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(
            Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location)!);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "src", "SentenceStudio.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new InvalidOperationException(
            "Could not locate repo root (expected src/SentenceStudio.sln).");
    }
}
