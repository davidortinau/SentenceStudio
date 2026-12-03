using System.Reflection;

namespace SentenceStudio.Native.Android.Tests;

/// <summary>
/// Issue 630: the Android head's warnings and errors go to Application Insights from a
/// production Release build and from no other, beside logcat, as the iOS head's do (issue
/// 545). What a line may carry is tested through the real exporter in
/// <c>NativeTelemetryLogProviderTests</c>; the provider is shared by the heads.
/// </summary>
public sealed class AndroidTelemetryContractTests
{
    [Fact]
    public void WarningsAndErrorsAreSentOnlyByAProductionReleaseBuild_AndFlushedBeforeTheAppStops()
    {
        var host = Text("AndroidServiceHost.cs");
        // Beside logcat, which is unchanged.
        Assert.Contains("logging.AddProvider(new AndroidLogProvider());", host);
        Assert.Contains("AndroidTelemetry.AddTo(logging, context);", host);
        Assert.Contains("AndroidTelemetry.WatchUnhandled(", host);

        var telemetry = Text("AndroidTelemetry.cs");
        Assert.Contains("RoleName = \"SentenceStudio.Native.Android\"", telemetry);
        // A Debug build does not compile the registration.
        var add = telemetry[telemetry.IndexOf("internal static void AddTo(", StringComparison.Ordinal)..];
        Assert.StartsWith("#if !DEBUG", add[(add.IndexOf('{') + 1)..].TrimStart());
        // One export for the process, whichever service host asks: the activity can be made again.
        Assert.Contains("_export ??= NativeTelemetryLogProvider.TryCreate(Options(context));", telemetry);
        // Unsent lines wait under the app's cache directory (kept, never backed up).
        Assert.Contains("context.CacheDir?.AbsolutePath", telemetry);
        // An unhandled exception's line is logged and sent before the process ends, whether
        // it came up through Java or on a thread of .NET's own.
        Assert.Contains("AndroidEnvironment.UnhandledExceptionRaiser +=", telemetry);
        Assert.Contains("AppDomain.CurrentDomain.UnhandledException +=", telemetry);
        Assert.Contains("TaskScheduler.UnobservedTaskException +=", telemetry);
        Assert.Contains("Flush(EndingLimit);", telemetry);
        // Leaving the foreground flushes off the main thread.
        Assert.Contains("_ = Task.Run(() => export.Flush(LeavingLimit));", telemetry);
        var activity = Text("MainActivity.cs");
        var stop = activity[activity.IndexOf("protected override void OnStop()", StringComparison.Ordinal)..];
        Assert.Contains("AndroidTelemetry.FlushOnLeavingForeground();", stop[..stop.IndexOf("    }", StringComparison.Ordinal)]);

        // The connection string is built in only for Release against the production API, and
        // is read from the settings file that already holds it: no copy in this project.
        var project = Text("SentenceStudio.Native.Android.csproj");
        Assert.Contains("SentenceStudio.AppLib/appsettings.Production.json", project);
        Assert.Contains(
            "<ItemGroup Condition=\"'$(Configuration)' != 'Debug' and '$(NativeTelemetryConnectionString)' != ''\">",
            project);
        Assert.Contains("'$(NativeAndroidApiUrl.TrimEnd(`/`))' == '$(_NativeProductionApiBaseUrl.TrimEnd(`/`))'", project);
        Assert.DoesNotContain("InstrumentationKey", project);
        Assert.DoesNotContain("InstrumentationKey", telemetry);
    }

    private static string Text(string name) => File.ReadAllText(Path.Combine(Root, name)).Replace("\r\n", "\n");

    private static string Root => typeof(AndroidTelemetryContractTests).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "NativeAndroidHeadRoot").Value!;
}
