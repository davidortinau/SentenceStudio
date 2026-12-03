using Azure.Core.Pipeline;
using Azure.Monitor.OpenTelemetry.Exporter;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenTelemetry.Logs;
using OpenTelemetry.Resources;
using SentenceStudio.Telemetry;

namespace SentenceStudio.Native.Diagnostics;

/// <summary>What a native head tells Application Insights about itself, and where to send.</summary>
/// <param name="ConnectionString">The Application Insights resource (write-only).</param>
/// <param name="RoleName">What tells this app's lines from the others' (<c>cloud_RoleName</c>).</param>
/// <param name="AppVersion">The product version, as Settings shows it.</param>
/// <param name="Build">The build number.</param>
/// <param name="Commit">The commit the build was made from.</param>
/// <param name="OsVersion">The system's version.</param>
/// <param name="StorageDirectory">
/// Where lines that could not be sent wait. The exporter's own default is the temporary
/// folder (<c>TMPDIR</c>), which a phone empties when it likes: give a folder that is kept
/// and is not backed up (<c>Library/Caches</c>).
/// </param>
internal sealed record NativeTelemetryOptions(
    string ConnectionString,
    string RoleName,
    string AppVersion,
    string Build,
    string Commit,
    string OsVersion,
    string StorageDirectory)
{
    /// <summary>For tests: where requests go in place of the network.</summary>
    internal HttpPipelineTransport? Transport { get; init; }
}

/// <summary>
/// The app's Warning-and-above lines, sent to Application Insights (issue 545): a failure on
/// a phone was known only if someone reported it or pulled the log file off the device.
/// </summary>
/// <remarks>
/// <para>Beside the file log, not in place of it. The file keeps every line whole on the
/// phone; this sends each line as <see cref="TelemetryScrub"/> allows, so no row of the
/// learner's data, email address or profile id leaves the device. No user id is attached, and
/// scopes are not read.</para>
/// <para>The exporter is the same one the MAUI apps and the server use
/// (<c>Azure.Monitor.OpenTelemetry.Exporter</c>), logs only. It batches, so
/// <see cref="Flush"/> is called when the app leaves the foreground and when an unhandled
/// exception is ending it. What cannot be sent (no network) waits in
/// <see cref="NativeTelemetryOptions.StorageDirectory"/> and is sent by a later run.</para>
/// <para>It is built on a background thread, so it adds nothing to the app's start, and no
/// failure of it reaches a caller: a log that cannot be sent must never take down the code
/// that was reporting another failure.</para>
/// </remarks>
internal sealed class NativeTelemetryLogProvider : ILoggerProvider
{
    internal const LogLevel MinimumLevel = LogLevel.Warning;

    private readonly NativeTelemetryOptions _options;
    private readonly Lazy<Pipeline?> _pipeline;
    private volatile bool _disposed;

    private NativeTelemetryLogProvider(NativeTelemetryOptions options)
    {
        _options = options;
        _pipeline = new Lazy<Pipeline?>(Build, LazyThreadSafetyMode.ExecutionAndPublication);
        // Ready before the first warning in the usual case; a line written sooner waits for it.
        _ = Task.Run(() => _pipeline.Value);
    }

    /// <summary>
    /// The provider, or null when this build sends nothing: no options means no connection
    /// string was built in (a Debug build, or one made against another API than production).
    /// </summary>
    internal static NativeTelemetryLogProvider? TryCreate(NativeTelemetryOptions? options) =>
        options is null || string.IsNullOrWhiteSpace(options.ConnectionString)
            ? null
            : new NativeTelemetryLogProvider(options);

    internal static bool Accepts(LogLevel level) => level is not LogLevel.None && level >= MinimumLevel;

    public ILogger CreateLogger(string categoryName) => new TelemetryLogger(this, categoryName);

    /// <summary>
    /// Sends what is batched, waiting no longer than <paramref name="timeout"/>. False when
    /// it could not be done in that time or there is nothing to send with. Never throws.
    /// </summary>
    internal bool Flush(TimeSpan timeout)
    {
        try
        {
            // Nothing was logged and nothing was built: there is nothing to send.
            if (_disposed || !_pipeline.IsValueCreated || _pipeline.Value is not { } pipeline)
                return false;
            return pipeline.Provider.ForceFlush((int)Math.Max(0, timeout.TotalMilliseconds));
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try
        {
            if (_pipeline.IsValueCreated)
                _pipeline.Value?.Services.Dispose();
        }
        catch (Exception)
        {
            // Closing the exporter is the last thing it does; a failure here loses nothing
            // that the offline folder does not already hold.
        }
    }

    private Pipeline? Build()
    {
        try
        {
            // The exporter's own usage figures, which it would send to Microsoft from the
            // phone. Its option for this is internal; these two variables are what it reads.
            Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_STATSBEAT_DISABLED", "true");
            Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_SDKSTATS_DISABLED", "true");
            var services = new ServiceCollection();
            services.AddLogging(logging =>
            {
                logging.SetMinimumLevel(MinimumLevel);
                logging.AddOpenTelemetry(telemetry =>
                {
                    // The message is the scrubbed line this provider hands over.
                    telemetry.IncludeFormattedMessage = true;
                    telemetry.IncludeScopes = false;
                    // The instance id is the default, a random id per run: the alternative is
                    // the host name, which on a phone is its owner's name for it.
                    telemetry.SetResourceBuilder(ResourceBuilder.CreateEmpty()
                        .AddService(_options.RoleName, serviceVersion: _options.AppVersion));
                    telemetry.AddAzureMonitorLogExporter(exporter =>
                    {
                        exporter.ConnectionString = _options.ConnectionString;
                        exporter.StorageDirectory = _options.StorageDirectory;
                        exporter.EnableLiveMetrics = false;
                        // The managed handler, named: the exporter keeps an unsent batch
                        // for later only when the failure came from System.Net.Http, and
                        // the default handler on iOS is the system's, whose failures do
                        // not (a line written offline would be dropped).
                        exporter.Transport = _options.Transport
                            ?? new HttpClientTransport(new HttpClient(new SocketsHttpHandler()));
                    });
                });
            });
            var provider = services.BuildServiceProvider();
            return new Pipeline(provider,
                provider.GetRequiredService<ILoggerFactory>(),
                provider.GetRequiredService<LoggerProvider>());
        }
        // Every failure, whatever its type (a connection string that does not parse, a folder
        // that cannot be made): the app runs without the export, and the file log has the lines.
        catch (Exception ex)
        {
            Console.Error.WriteLine($"Application Insights export is off ({ex.GetType().Name}).");
            return null;
        }
    }

    private void Send(string category, LogLevel level, EventId eventId, object? state, Exception? exception)
    {
        if (_disposed || _pipeline.Value is not { } pipeline)
            return;
        var (message, values) = TelemetryScrub.Line(state);
        var exceptionText = TelemetryScrub.ExceptionAsText(exception);
        if (exceptionText is not null)
            message = $"{message}\n{exceptionText}";

        // The exporter sends a line with an exception as an exception record, which has no
        // place for the line's own message but this one (it arrives as "OriginalFormat").
        var properties = new List<KeyValuePair<string, object?>>(values.Count + 5)
        {
            new("{OriginalFormat}", message),
        };
        foreach (var value in values)
            properties.Add(new(value.Key, value.Value));
        properties.Add(new("app.version", _options.AppVersion));
        properties.Add(new("app.build", _options.Build));
        properties.Add(new("app.commit", _options.Commit));
        properties.Add(new("os.version", _options.OsVersion));

        pipeline.Loggers.CreateLogger(category).Log(level, new EventId(eventId.Id), properties,
            exceptionText is null ? exception : null, (_, _) => message);
    }

    private sealed record Pipeline(ServiceProvider Services, ILoggerFactory Loggers, LoggerProvider Provider);

    private sealed class TelemetryLogger(NativeTelemetryLogProvider owner, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => Accepts(logLevel);

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
                return;
            try
            {
                owner.Send(category, logLevel, eventId, state, exception);
            }
            catch (Exception)
            {
                // The caller is often the handler of another failure, and the line is in the
                // file log whatever happens here.
            }
        }
    }
}
