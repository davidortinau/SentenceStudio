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
/// messages and stack), which is the point of it.</para>
/// </remarks>
internal sealed class NativeFileLogProvider : ILoggerProvider
{
    internal const string CurrentName = "app.log";
    internal const string PreviousName = "app.previous.log";
    internal const long DefaultMaxBytes = 512 * 1024;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _gate = new();
    private readonly string _folder;
    private readonly string _header;
    private readonly long _maxBytes;
    private readonly TimeProvider _time;
    private FileStream? _stream;
    private bool _stopped;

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
            _stopped = true;
            _stream?.Dispose();
            _stream = null;
        }
    }

    internal static string Format(DateTimeOffset at, LogLevel level, string category,
        string message, Exception? exception)
    {
        var text = new StringBuilder(160)
            .Append(at.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture))
            .Append(" [").Append(level).Append("] ")
            .Append(category).Append(": ").Append(message).Append('\n');
        if (exception is not null)
            foreach (var line in exception.ToString().Split('\n'))
                text.Append("    ").Append(line.TrimEnd('\r')).Append('\n');
        return text.ToString();
    }

    private void Write(LogLevel level, string category, string message, Exception? exception)
    {
        var bytes = Utf8.GetBytes(Format(_time.GetLocalNow(), level, category, message, exception));
        lock (_gate)
        {
            if (_stopped)
                return;
            try
            {
                _stream ??= Open();
                if (_stream.Length > 0 && _stream.Length + bytes.Length > _maxBytes)
                {
                    _stream.Dispose();
                    _stream = null;
                    File.Move(CurrentPath, PreviousPath, overwrite: true);
                    _stream = Open();
                }
                _stream.Write(bytes);
                _stream.Flush();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A log that cannot be written must not take the caller down with it, and
                // must not try again on every line. The console still has what follows.
                _stopped = true;
                _stream?.Dispose();
                _stream = null;
                Console.Error.WriteLine(
                    $"The app log file stopped ({ex.GetType().Name}); logging continues on the console.");
            }
        }
    }

    private FileStream Open()
    {
        Directory.CreateDirectory(_folder);
        var stream = new FileStream(CurrentPath, FileMode.Append, FileAccess.Write,
            FileShare.Read | FileShare.Delete);
        var opened = Utf8.GetBytes(Format(_time.GetLocalNow(), LogLevel.Information,
            nameof(NativeFileLogProvider), _header, exception: null));
        stream.Write(opened);
        stream.Flush();
        return stream;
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
