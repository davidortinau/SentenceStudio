using Azure.Monitor.OpenTelemetry.Exporter;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace SentenceStudio.Telemetry;

/// <summary>
/// The Azure Monitor log exporter with <see cref="TelemetryScrub"/> in front of it (issue
/// 631): for a sender that runs on a learner's device, where no line sent to Application
/// Insights may carry a row of their data, an email address or a profile id.
/// </summary>
public static class ScrubbedAzureMonitorLogs
{
    /// <summary>
    /// Registers the scrub, then the exporter, in that order: the exporter's batch copies a
    /// line when it takes it, so the scrub has to have run by then. Scopes are turned off for
    /// this logger: a processor cannot rewrite them, and the HTTP client's scope is the
    /// request's whole address.
    /// </summary>
    public static OpenTelemetryLoggerOptions AddScrubbedAzureMonitorLogExporter(
        this OpenTelemetryLoggerOptions logging, Action<AzureMonitorExporterOptions> configure)
    {
        logging.IncludeScopes = false;
        logging.AddProcessor(new TelemetryScrubLogProcessor());
        return logging.AddAzureMonitorLogExporter(configure);
    }
}

/// <summary>
/// Rewrites each log line to what <see cref="TelemetryScrub"/> allows before an exporter
/// reads it: the message, the placeholder values (the exporter sends each as a custom
/// property) and an exception whose text holds an email address or an id.
/// </summary>
/// <remarks>
/// Every processor and exporter registered after this one sees the rewritten line, so
/// register it only on a logger whose exporters all leave the device.
/// </remarks>
public sealed class TelemetryScrubLogProcessor : BaseProcessor<LogRecord>
{
    public override void OnEnd(LogRecord data)
    {
        var (message, values) = TelemetryScrub.Line(data.Attributes);
        var exceptionText = TelemetryScrub.ExceptionAsText(data.Exception);
        if (exceptionText is not null)
        {
            // It cannot go as an exception, whose message the exporter reads itself.
            message = $"{message}\n{exceptionText}";
            data.Exception = null;
        }

        // With an exception the exporter has no place for the line's own message but this
        // one (it arrives as "OriginalFormat").
        var attributes = new List<KeyValuePair<string, object?>>(values.Count + 1)
        {
            new("{OriginalFormat}", message),
        };
        foreach (var value in values)
            attributes.Add(new(value.Key, value.Value));

        data.Attributes = attributes;
        data.FormattedMessage = message;
        data.Body = message;
    }
}
