using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace SentenceStudio.Native.Diagnostics;

/// <summary>
/// The app's own log, kept in a file on the device (Captain, 2026-11-30: an error on his phone
/// could not be named afterwards, because a phone discards what an app writes to its console).
/// </summary>
/// <remarks>
/// <para>Two files in one folder: <see cref="CurrentName"/> and, once that reaches the size
/// limit, the one before it as <see cref="PreviousName"/>. Nothing else is ever written or
/// removed there. Every line is flushed as it is written, so what led up to a crash or a
/// suspension is on disk.</para>
/// <para>The file never leaves the device by itself. It holds the app's own messages from
/// Information up, any other library's from Warning up, and an exception in full (types,
/// messages and stack), which is the point of it. Some of those lines carry the learner's
/// own data, so the file stays in the app's container, beside the database.</para>
/// </remarks>
internal sealed class NativeFileLogProvider : ILoggerProvider
{
    internal const string CurrentName = "app.log";
    internal const string PreviousName = "app.previous.log";
    /// <summary>
    /// Two megabytes a file. An hour of study writes about a hundred kilobytes (a sync is
    /// five lines), so the two files hold days of use, and a failure is still there when
    /// someone comes to look for it.
    /// </summary>
    internal const long DefaultMaxBytes = 2 * 1024 * 1024;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _gate = new();
    private readonly string _folder;
    private readonly string _header;
    private readonly long _maxBytes;
    private readonly TimeProvider _time;
    private FileStream? _stream;
    private bool _disposed;
    // A write that failed: when, why, how many lines were not written since, and when to try again.
    private DateTimeOffset? _failedAt;
    private string? _failure;
    private long _lost;
    private DateTimeOffset _retryAt;

    /// <param name="folder">The folder that holds the two files; created when absent.</param>
    /// <param name="header">One line written each time the file is opened (the app and its version).</param>
    /// <param name="maxBytes">The size at which the current file becomes the previous one.</param>
    /// <param name="time">The clock; lines carry the device's local time with its offset.</param>
    internal NativeFileLogProvider(string folder, string header,
        long maxBytes = DefaultMaxBytes, TimeProvider? time = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxBytes);
        _folder = folder;
        _header = header;
        _maxBytes = maxBytes;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>How long a file that could not be written is left alone before the next try.</summary>
    internal static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(1);

    internal string CurrentPath => Path.Combine(_folder, CurrentName);
    internal string PreviousPath => Path.Combine(_folder, PreviousName);

    /// <summary>
    /// What is worth keeping: the app's own messages from Information up, anything from
    /// Warning up. Other libraries' Information (every SQL command, every request) would turn
    /// the file over in minutes and push out the lines that matter.
    /// </summary>
    internal static bool Accepts(string category, LogLevel level) =>
        level is not LogLevel.None && (level >= LogLevel.Warning
            || (level >= LogLevel.Information
                && category.StartsWith("SentenceStudio", StringComparison.Ordinal)));

    public ILogger CreateLogger(string categoryName) => new FileLogger(this, categoryName);

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Close();
        }
    }

    internal static string Format(DateTimeOffset at, LogLevel level, string category,
        string message, Exception? exception)
    {
        var text = new StringBuilder(160)
            .Append(at.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture))
            .Append(" [").Append(level).Append("] ")
            .Append(category).Append(": ");
        // One entry starts at the margin; the rest of a message of several lines and the
        // exception are indented under it.
        var first = true;
        foreach (var line in message.Split('\n'))
        {
            text.Append(first ? string.Empty : "    ").Append(line.TrimEnd('\r')).Append('\n');
            first = false;
        }
        if (exception is not null)
            foreach (var line in exception.ToString().Split('\n'))
                text.Append("    ").Append(line.TrimEnd('\r')).Append('\n');
        return text.ToString();
    }

    private void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var now = _time.GetLocalNow();
        var bytes = Utf8.GetBytes(Format(now, level, category, message, exception));
        lock (_gate)
        {
            if (_disposed)
                return;
            if (_failedAt is not null && now < _retryAt)
            {
                _lost++;
                return;
            }
            try
            {
                _stream ??= Open(now);
                if (_failedAt is { } since)
                {
                    // The gap is said in the file itself: the console that heard about it
                    // is discarded on a phone.
                    var gap = Utf8.GetBytes(Format(now, LogLevel.Warning, nameof(NativeFileLogProvider),
                        $"The log could not be written from {since:yyyy-MM-dd'T'HH:mm:ss.fffzzz} ({_failure}); {_lost} lines were lost.",
                        exception: null));
                    _stream.Write(gap);
                    _failedAt = null;
                    _failure = null;
                    _lost = 0;
                }
                if (_stream.Length + bytes.Length > _maxBytes)
                {
                    Close();
                    File.Move(CurrentPath, PreviousPath, overwrite: true);
                    _stream = Open(now);
                }
                _stream.Write(bytes);
            }
            // Every failure, whatever its type: a log that cannot be written must never take
            // its caller down (the caller is often the handler of another failure). The file
            // is left alone for a while and tried again, so one full disk does not end the
            // log for as long as the app runs.
            catch (Exception ex)
            {
                _failedAt ??= now;
                _failure = ex.GetType().Name;
                _lost++;
                _retryAt = now + RetryInterval;
                Close();
            }
        }
    }

    // Unbuffered: a line is on disk when Write returns, and closing has nothing left to
    // write, so it cannot fail a second time with the line that just failed.
    private FileStream Open(DateTimeOffset now)
    {
        Directory.CreateDirectory(_folder);
        var stream = new FileStream(CurrentPath, FileMode.Append, FileAccess.Write,
            FileShare.Read | FileShare.Delete, bufferSize: 0);
        try
        {
            stream.Write(Utf8.GetBytes(Format(now, LogLevel.Information,
                nameof(NativeFileLogProvider), _header, exception: null)));
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private void Close()
    {
        var stream = _stream;
        _stream = null;
        try
        {
            stream?.Dispose();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
            or ObjectDisposedException)
        {
            // Nothing is buffered, so nothing is lost by a close that fails.
        }
    }

    private sealed class FileLogger(NativeFileLogProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => Accepts(category, logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel))
                owner.Write(logLevel, category, formatter(state, exception), exception);
        }
    }
}
