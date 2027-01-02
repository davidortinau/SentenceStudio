using System.Runtime.CompilerServices;
using System.Xml.Linq;
using SentenceStudio.Native.iOS.Platform;

namespace SentenceStudio.Native.iOS.Tests;

public sealed class NativeHeadContractTests
{
    [Theory]
    [InlineData("https://example.invalid/", false)]
    [InlineData("http://localhost:56301/", true)]
    [InlineData("http://127.0.0.1:56301/", true)]
    public void NativeApiEndpoint_AcceptsHttpsOrExplicitDebugLoopback(
        string input, bool allowLocalHttp) =>
        Assert.Equal(input, NativeApiEndpoint.Validate(input, allowLocalHttp).AbsoluteUri);

    [Theory]
    [InlineData("http://localhost:56301/", false)]
    [InlineData("http://api.example.invalid/", true)]
    [InlineData("https://person:secret@example.invalid/", true)]
    [InlineData("https://example.invalid/profile", true)]
    [InlineData("https://example.invalid/?token=x", true)]
    [InlineData("file:///tmp/api", true)]
    public void NativeApiEndpoint_RejectsInsecureOrNonRootConfiguration(
        string input, bool allowLocalHttp) =>
        Assert.Throws<ArgumentException>(() =>
            NativeApiEndpoint.Validate(input, allowLocalHttp));

    /// <summary>
    /// The iOS bindings end the app when an AVAudioPlayer is disposed inside its own "finished"
    /// report, so a player that has been given a handler goes through AudioPlayerRelease.
    /// </summary>
    [Fact]
    public void AnAudioPlayerThatReportsItsEnd_IsReleasedAfterTheReport()
    {
        var listening = Directory.EnumerateFiles(HeadPath, "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Contains("/obj/") && !file.Contains("/bin/"))
            .Select(file => (Name: Path.GetFileName(file), Text: File.ReadAllText(file)))
            .Where(file => file.Text.Contains(".FinishedPlaying -=")).ToList();
        Assert.Equal(3, listening.Count);
        Assert.All(listening, file =>
        {
            var release = file.Text[file.Text.LastIndexOf(".FinishedPlaying -=", StringComparison.Ordinal)..];
            Assert.Contains("AudioPlayerRelease.StopAndRelease(", release);
            Assert.DoesNotMatch(@"_?player\??\.Dispose\(\)", release);
        });
        var helper = File.ReadAllText(Path.Combine(HeadPath, "Platform", "AudioPlayerRelease.cs"));
        Assert.Matches(@"DispatchQueue\.MainQueue\.DispatchAsync\(\(\) =>\s*\{\s*player\.Dispose\(\);", helper);
    }

    [Fact]
    public void NativeProject_IsIosSwiftUiWithIsolatedDebugAndReleaseIds()
    {
        var project = XDocument.Load(Path.Combine(HeadPath, "SentenceStudio.Native.iOS.csproj"));
        Assert.Equal("net11.0-ios", project.Descendants("TargetFramework").Single().Value);
        Assert.Contains(project.Descendants("ProjectReference"),
            reference => reference.Attribute("Include")?.Value
                == "../SentenceStudio.Native/SentenceStudio.Native.csproj");
        Assert.Contains(project.Descendants("ProjectReference"),
            reference => reference.Attribute("Include")?.Value
                == "../SentenceStudio.Shared/SentenceStudio.Shared.csproj");
        Assert.Contains(project.Descendants("PackageReference"),
            reference => reference.Attribute("Include")?.Value == "Microsoft.SwiftUI");
        Assert.Contains(project.Descendants("PackageReference"),
            reference => reference.Attribute("Include")?.Value == "Microsoft.Maui.Essentials");
        Assert.Equal("true", project.Descendants("UseMauiEssentials").Single().Value);
        var bridge = BridgeVersion(project);
        Assert.Matches(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$", bridge);
        // 0.1.x was the node bridge that had this package ID before.
        Assert.DoesNotMatch(@"^0\.1\.", bridge);
        // The old-bridge UI sources are deleted, not excluded from the build.
        var head = HeadPath;
        Assert.DoesNotContain(Directory.EnumerateFiles(Path.Combine(head, "App"), "*.cs"),
            file => Path.GetFileName(file).StartsWith("Application", StringComparison.Ordinal)
                || Path.GetFileName(file) == "SceneNavigation.cs");
        foreach (var retired in new[] { "Features", "Next", "LearningResources" })
            Assert.False(Directory.Exists(Path.Combine(head, retired)), retired);
        foreach (var removed in new[] { "Styling/NativeForm.cs", "Styling/SourceUiStyle.cs",
                     "Styling/SourceUiMessages.cs", "Platform/NativeSystemState.cs" })
            Assert.False(File.Exists(Path.Combine(head, removed)), removed);
        Assert.DoesNotContain(project.Descendants("PackageReference"), reference =>
        {
            var packageId = reference.Attribute("Include")?.Value ?? string.Empty;
            return packageId.StartsWith("Microsoft.Maui.Controls", StringComparison.OrdinalIgnoreCase)
                || packageId.Contains("MauiReactor", StringComparison.OrdinalIgnoreCase)
                || packageId.Contains("Reactor.Maui", StringComparison.OrdinalIgnoreCase)
                || packageId.Contains("BlazorWebView", StringComparison.OrdinalIgnoreCase)
                || packageId.Contains("Comet", StringComparison.OrdinalIgnoreCase);
        });
        Assert.DoesNotContain(project.Descendants("ProjectReference"), reference =>
            (reference.Attribute("Include")?.Value ?? string.Empty).Contains(
                "MauiCompatibility", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(3, project.Descendants("ApplicationId").Count());
        Assert.All(project.Descendants("ApplicationId"), id =>
            Assert.Contains(".native.", id.Value, StringComparison.Ordinal));
        Assert.Contains(project.Descendants("ApplicationId"), id =>
            id.Attribute("Condition")?.Value.Contains("NativePreviewSurface",
                StringComparison.Ordinal) == true
            && id.Value.EndsWith(".fixture", StringComparison.Ordinal));
        Assert.Contains(project.Descendants("AssemblyAttribute"), item =>
            item.Attribute("Condition")?.Value.Contains("NativePreviewAppearance",
                StringComparison.Ordinal) == true
            && item.Elements("_Parameter1").Single().Value
                == "SentenceStudio.Native.PreviewAppearance");
    }

    [Fact]
    public void LauncherTitle_UsesDefaultAndAllowsPerBuildReviewLabelWithoutChangingIdentity()
    {
        var project = XDocument.Load(Path.Combine(
            HeadPath, "SentenceStudio.Native.iOS.csproj"));
        var manifest = XDocument.Load(Path.Combine(HeadPath, "Info.plist"));

        var titles = project.Descendants("ApplicationTitle").ToArray();
        Assert.Equal(2, titles.Length);
        Assert.Equal("moeum", titles[0].Value);
        Assert.Equal("SS Review", titles[1].Value);
        Assert.Equal(
            "'$(ApplicationId)' == 'com.simplyprofound.sentencestudio.native.pageui.kaylee'",
            titles[1].Attribute("Condition")?.Value);
        Assert.DoesNotContain(manifest.Descendants("key"),
            key => key.Value == "CFBundleDisplayName");
        Assert.Equal("com.simplyprofound.sentencestudio.native.debug",
            project.Descendants("ApplicationId").Single(id =>
                id.Attribute("Condition")?.Value
                    == "'$(Configuration)' == 'Debug'").Value);
        Assert.DoesNotContain("NativeApplicationTitle",
            File.ReadAllText(Path.Combine(HeadPath,
                "SentenceStudio.Native.iOS.csproj")));
    }

    [Fact]
    public void NativePreferences_UsesEssentialsWithoutChangingCredentialNamespaceOrAllowingBulkClear()
    {
        var preferences = File.ReadAllText(Path.Combine(
            HeadPath, "Platform", "NativePreferences.cs"));
        Assert.Contains("Preferences.Default.Get(key, defaultValue)", preferences);
        Assert.Contains("Preferences.Default.Set(key, value)", preferences);
        Assert.Contains("Preferences.Default.Remove(key)", preferences);
        Assert.DoesNotContain("Preferences.Default.Clear(", preferences);

        var program = File.ReadAllText(Path.Combine(HeadPath, "Program.cs"));
        Assert.Contains("SwiftUIApplication.Run(root, controller.OnScenePhaseChanged)", program);
        Assert.DoesNotContain("Platform.Init(", program);
        Assert.DoesNotContain("SceneDelegate", program);

        var services = File.ReadAllText(Path.Combine(HeadPath, "NativeServices.cs"));
        Assert.Contains("services.AddSingleton<IPreferencesService, NativePreferences>();", services);
        Assert.Contains("services.AddSingleton<ISecureStorageService, NativeKeychain>();", services);
        Assert.Contains("new IdentityAuthService(", services);
        Assert.Contains("services.AddSingleton<IAuthService, NativeProfileAuthService>();", services);
    }

    [Fact]
    public void AgentAndLocalNetworking_AreDebugOnlyAndReleaseHasNoReferences()
    {
        var project = XDocument.Load(Path.Combine(HeadPath, "SentenceStudio.Native.iOS.csproj"));
        var agentReferences = project.Descendants("NativeReference").ToList();
        Assert.Equal(2, agentReferences.Count);
        Assert.All(agentReferences, reference =>
            Assert.Contains("'$(Configuration)' == 'Debug'",
                reference.Parent!.Attribute("Condition")!.Value, StringComparison.Ordinal));
        var debugNetworking = Assert.Single(project.Descendants("PartialAppManifest"));
        Assert.Contains("'$(Configuration)' == 'Debug'",
            debugNetworking.Attribute("Condition")!.Value, StringComparison.Ordinal);
        var shim = File.ReadAllText(Path.Combine(HeadPath, "Native", "AilohaDebugShim.swift"));
        Assert.Contains("portFallbackCount: 32", shim);
    }

    [Fact]
    public void QuizAudio_KeepsAClipOnlyWhenTheApiConfirmedTheRequestedVoice()
    {
        var media = File.ReadAllText(Path.Combine(HeadPath, "Platform/NativeQuizMedia.cs"));

        // The history row and file are written only inside the branch that checks the clip; a
        // substituted clip or one from an older server (no voice reported) plays but is not kept.
        var guard = media.IndexOf("SpeechClipStream.MustNotKeep(stream)", StringComparison.Ordinal);
        var save = media.IndexOf("SaveStreamHistoryAsync", StringComparison.Ordinal);
        var write = media.IndexOf("File.WriteAllBytesAsync(path, bytes", StringComparison.Ordinal);
        Assert.True(guard >= 0, "the cache write must check SpeechClipStream.MustNotKeep");
        Assert.True(save > guard && write > guard);
        Assert.Equal(1, media.Split("SaveStreamHistoryAsync").Length - 1);
    }

    [Fact]
    public void QuizPhotos_UseTheCredentialFreeRedirectBoundedLoader()
    {
        var media = File.ReadAllText(Path.Combine(
            HeadPath, "Platform/NativeQuizMedia.cs"));

        // Third-party photo URLs redirect; the shared loader follows HTTPS-only
        // hops with its own plain handler, never the owner-bound API client.
        Assert.Contains("private readonly NativeRemotePhotoLoader _photos = new(", media);
        Assert.Contains("await _photos.LoadAsync(uri, cancellationToken)", media);
        Assert.DoesNotContain("HttpClient", media);
        Assert.DoesNotContain("Authorization", media);
        Assert.DoesNotContain("OwnerBound", media);
    }

    [Fact]
    public void AuthenticatedSample_IsOptInAndDebugOnly()
    {
        var project = XDocument.Load(Path.Combine(HeadPath, "SentenceStudio.Native.iOS.csproj"));
        var owner = Assert.Single(project.Descendants("AssemblyAttribute")
            .Where(item => item.Element("_Parameter1")?.Value
                == "SentenceStudio.Native.AuthenticatedSampleOwnerId"));
        Assert.Contains("'$(Configuration)' == 'Debug'",
            owner.Parent!.Attribute("Condition")!.Value, StringComparison.Ordinal);
        Assert.Contains("NativeAuthenticatedSampleOwnerId",
            owner.Parent.Attribute("Condition")!.Value, StringComparison.Ordinal);
    }

    [Fact]
    public void SwiftUiPackage_UsesTheWorktreeOwnedFeed()
    {
        var config = XDocument.Load(Path.Combine(HeadPath, "NuGet.Config"));
        var source = Assert.Single(config.Descendants("packageSources")
            .Descendants("add"));
        Assert.Equal("swiftui-local", source.Attribute("key")?.Value);
        var feed = source.Attribute("value")!.Value;
        Assert.False(Path.IsPathRooted(feed));
        Assert.Equal(Path.GetFullPath(Path.Combine(HeadPath, "../../lib/swiftui")),
            Path.GetFullPath(Path.Combine(HeadPath, feed)));
        Assert.True(Directory.Exists(Path.Combine(HeadPath, feed)));

        var mapping = Assert.Single(config.Descendants("packageSource"));
        Assert.Equal("swiftui-local", mapping.Attribute("key")?.Value);
        Assert.Equal("Microsoft.SwiftUI",
            Assert.Single(mapping.Descendants("package")).Attribute("pattern")?.Value);
    }

    [Fact]
    public void InfoPlist_EnablesFullScreenIphoneAndIpadOnIos26()
    {
        var manifest = XDocument.Load(Path.Combine(HeadPath, "Info.plist"));
        var fields = manifest.Descendants("key").Select(key => key.Value).ToArray();
        Assert.Contains("UILaunchScreen", fields);
        Assert.DoesNotContain("UIApplicationSceneManifest", fields);
        Assert.Contains("UIDeviceFamily", fields);
        Assert.Equal(["1", "2"], manifest.Descendants("integer").Select(element => element.Value));
        Assert.Equal("26.0", XDocument.Load(Path.Combine(HeadPath, "SentenceStudio.Native.iOS.csproj"))
            .Descendants("SupportedOSPlatformVersion").Single().Value);
    }

    private static string HeadPath => Path.GetFullPath(
        Path.Combine(Path.GetDirectoryName(CurrentFile())!, "../../src/SentenceStudio.Native.iOS"));

    private static string BridgeVersion(XDocument project) =>
        project.Descendants("PackageVersion")
            .Single(item => item.Attribute("Include")?.Value == "Microsoft.SwiftUI")
            .Attribute("Version")?.Value ?? string.Empty;

    private static string CurrentFile([CallerFilePath] string file = "") => file;
}
