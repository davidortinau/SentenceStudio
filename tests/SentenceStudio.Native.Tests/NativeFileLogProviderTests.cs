using Microsoft.Extensions.Logging;
using SentenceStudio.Native.Diagnostics;

namespace SentenceStudio.Native.Tests;

/// <summary>
/// The log kept on the device (Captain, 2026-11-30: the error behind "Unable to load plan"
/// on his phone could not be named afterwards; the app's log went only to a console the
/// phone discards).
/// </summary>
public sealed class NativeFileLogProviderTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(),
        "ss-file-log-" + Guid.NewGuid().ToString("N"));
    private readonly FixedClock _time = new();

    /// <summary>12:58:04.250 PM at six hours behind UTC, whatever zone the tests run in; moved only by a test.</summary>
    private sealed class FixedClock : TimeProvider
    {
        internal DateTimeOffset Now { get; set; } = new(2026, 11, 30, 18, 58, 4, 250, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;

        public override TimeZoneInfo LocalTimeZone { get; } =
            TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(-6), "test", "test");
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
            Directory.Delete(_folder, recursive: true);
    }

    private NativeFileLogProvider Provider(long maxBytes = NativeFileLogProvider.DefaultMaxBytes) =>
        new(_folder, "Log opened by the test.", maxBytes, _time);

    [Fact]
    public void AnErrorIsOnDiskWithItsExceptionInFullBeforeTheProviderIsClosed()
    {
        using var provider = Provider();
        var logger = provider.CreateLogger("SentenceStudio.Native.iOS.App.ApplicationController");
        Exception failure;
        try
        {
            throw new InvalidOperationException("outer detail",
                new IOException("Software caused connection abort"));
        }
        catch (InvalidOperationException ex)
        {
            failure = ex;
        }

        logger.LogError(failure, "Action failed at {Destination}.", "Dashboard");

        // Read while the provider still holds the file: a crash or a suspension must not
        // be able to lose the line.
        var text = ReadShared(provider.CurrentPath);
        Assert.Contains("2026-11-30T12:58:04.250-06:00 [Information] NativeFileLogProvider: Log opened by the test.", text);
        Assert.Contains("2026-11-30T12:58:04.250-06:00 [Error] SentenceStudio.Native.iOS.App.ApplicationController: Action failed at Dashboard.", text);
        Assert.Contains("    System.InvalidOperationException: outer detail", text);
        Assert.Contains("System.IO.IOException: Software caused connection abort", text);
        Assert.Contains(nameof(AnErrorIsOnDiskWithItsExceptionInFullBeforeTheProviderIsClosed), text);
    }

    [Theory]
    [InlineData("SentenceStudio.Native.NativeSyncMonitor", LogLevel.Information, true)]
    [InlineData("SentenceStudio.Native.NativeSyncMonitor", LogLevel.Debug, false)]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Information, false)]
    [InlineData("Microsoft.EntityFrameworkCore.Database.Command", LogLevel.Warning, true)]
    [InlineData("System.Net.Http.HttpClient.Default.ClientHandler", LogLevel.Error, true)]
    [InlineData("SentenceStudio.Native.NativeSyncMonitor", LogLevel.None, false)]
    public void TheAppsOwnLinesAreKeptFromInformationAndOthersFromWarning(
        string category, LogLevel level, bool kept)
    {
        Assert.Equal(kept, NativeFileLogProvider.Accepts(category, level));
        using var provider = Provider();
        Assert.Equal(kept, provider.CreateLogger(category).IsEnabled(level));
    }

    [Fact]
    public void ALineThatIsNotKeptCreatesNoFile()
    {
        using var provider = Provider();
        provider.CreateLogger("Microsoft.EntityFrameworkCore.Database.Command")
            .LogInformation("Executed DbCommand");
        Assert.False(File.Exists(provider.CurrentPath));
    }

    [Fact]
    public void AFullFileBecomesThePreviousOneAndNothingElseIsKept()
    {
        using var provider = Provider(maxBytes: 600);
        var logger = provider.CreateLogger("SentenceStudio.Test");
        for (var index = 0; index < 40; index++)
            logger.LogInformation("Line {Index} {Padding}", index, new string('x', 60));

        Assert.Equal(
            new[] { NativeFileLogProvider.CurrentName, NativeFileLogProvider.PreviousName },
            Directory.GetFiles(_folder).Select(Path.GetFileName).Order().ToArray());
        Assert.True(new FileInfo(provider.CurrentPath).Length <= 600);
        Assert.True(new FileInfo(provider.PreviousPath).Length <= 600);
        // The newest line is in the current file; the two files together end with the
        // latest lines in order.
        var current = ReadShared(provider.CurrentPath);
        Assert.Contains("Line 39 ", current);
        Assert.Contains("Log opened by the test.", current);
        var previous = File.ReadAllText(provider.PreviousPath);
        Assert.DoesNotContain("Line 39 ", previous);
        Assert.DoesNotContain("Line 0 ", previous + current);
    }

    [Fact]
    public void ALaterRunAddsToTheSameFile()
    {
        using (var first = Provider())
            first.CreateLogger("SentenceStudio.Test").LogWarning("From the first run.");
        using var second = Provider();
        second.CreateLogger("SentenceStudio.Test").LogWarning("From the second run.");

        var text = ReadShared(second.CurrentPath);
        Assert.Contains("From the first run.", text);
        Assert.Contains("From the second run.", text);
        Assert.Equal(2, text.Split("Log opened by the test.").Length - 1);
    }

    [Fact]
    public void AFileThatCannotBeWrittenNeverFailsTheCallerAndTheGapIsSaidWhenItWorksAgain()
    {
        // A file where the folder should be: the folder cannot be created.
        File.WriteAllText(_folder, "in the way");
        using var provider = Provider();
        var logger = provider.CreateLogger("SentenceStudio.Test");
        logger.LogError("First.");
        logger.LogError("Second.");
        Assert.Equal("in the way", File.ReadAllText(_folder));

        // The obstacle goes, but the file is left alone until the interval has passed.
        File.Delete(_folder);
        logger.LogError("Third.");
        Assert.False(Directory.Exists(_folder));

        _time.Now += NativeFileLogProvider.RetryInterval;
        logger.LogError("Fourth.");

        var text = ReadShared(provider.CurrentPath);
        Assert.Contains(
            "[Warning] NativeFileLogProvider: The log could not be written from 2026-11-30T12:58:04.250-06:00 (IOException); 3 lines were lost.",
            text);
        Assert.Contains("Fourth.", text);
        Assert.DoesNotContain("First.", text);
        Assert.True(text.IndexOf("lines were lost", StringComparison.Ordinal)
            < text.IndexOf("Fourth.", StringComparison.Ordinal));

        // And it says so once.
        logger.LogError("Fifth.");
        Assert.Equal(1, ReadShared(provider.CurrentPath).Split("lines were lost").Length - 1);
    }

    [Fact]
    public void ALineLargerThanTheLimitIsWrittenWholeAndTheNextOneStartsANewFile()
    {
        using var provider = Provider(maxBytes: 400);
        var logger = provider.CreateLogger("SentenceStudio.Test");
        logger.LogError("Big {Padding} end-of-big", new string('x', 2000));
        logger.LogError("After.");

        Assert.Contains("end-of-big", File.ReadAllText(provider.PreviousPath));
        var current = ReadShared(provider.CurrentPath);
        Assert.Contains("After.", current);
        Assert.DoesNotContain("end-of-big", current);
    }

    [Fact]
    public void AMessageOfSeveralLinesStaysOneEntry()
    {
        using var provider = Provider();
        provider.CreateLogger("SentenceStudio.Test").LogWarning("Failed executing\r\nSELECT 1\nFROM t");

        var lines = ReadShared(provider.CurrentPath).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(4, lines.Length);
        Assert.EndsWith("SentenceStudio.Test: Failed executing", lines[1]);
        Assert.Equal("    SELECT 1", lines[2]);
        Assert.Equal("    FROM t", lines[3]);
    }

    [Fact]
    public void LinesWrittenFromManyThreadsAreAllWhole()
    {
        using var provider = Provider();
        var logger = provider.CreateLogger("SentenceStudio.Test");
        Parallel.For(0, 200, index => logger.LogInformation("Entry {Index} end", index));

        var lines = ReadShared(provider.CurrentPath)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(201, lines.Length);
        Assert.All(lines.Skip(1), line => Assert.Matches(@"SentenceStudio\.Test: Entry \d+ end$", line));
    }

    private static string ReadShared(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
