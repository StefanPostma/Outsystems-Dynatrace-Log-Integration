using OutSystems.ExternalLibraries.SDK;

namespace OutSystemsDynatrace.Connector
{
    [OSInterface(
        Name = "DynatraceConnector",
        Description = "Sends logs, traces and metrics from ODC apps to Dynatrace over OpenTelemetry, and imports Dynatrace dashboards.",
        IconResourceName = "OutSystemsDynatrace.Connector.Resources.icon.png")]
    public interface IDynatraceConnector
    {
        [OSAction(Description = "Creates a new W3C trace context. Pass its Traceparent as the traceparent header on outgoing calls.")]
        TraceContext NewTraceContext(
            [OSParameter(Description = "Sampled flag. Defaults to true.")] bool? sampled = null);

        [OSAction(Description = "Reads a traceparent header value. IsValid is false when the value is malformed.")]
        void ParseTraceparent(
            [OSParameter(Description = "The traceparent header value.")] string traceparent,
            out bool isValid,
            out string traceId,
            out string spanId,
            out bool sampled);

        [OSAction(Description = "Sends log records to Dynatrace over OTLP. Large sets are split into several requests and retried on 429 and 5xx. Attribute values with sensitive keys are redacted unless Redact is false.")]
        SendResult SendLogs(
            [OSParameter(Description = "OTLP base URL, https://<environment-id>.live.dynatrace.com/api/v2/otlp")] string endpoint,
            [OSParameter(Description = "Dynatrace platform token with the openpipeline logs ingest scope.")] string token,
            [OSParameter(Description = "The service that produced the logs.")] ResourceInfo resource,
            [OSParameter(Description = "The log records.")] IEnumerable<LogEntry> logs,
            [OSParameter(Description = "Redact sensitive attribute values. Defaults to true.")] bool? redact = null);

        [OSAction(Description = "Sends finished spans to Dynatrace over OTLP. Spans without valid ids or a name are skipped and counted.")]
        SendResult SendSpans(
            [OSParameter(Description = "OTLP base URL, https://<environment-id>.live.dynatrace.com/api/v2/otlp")] string endpoint,
            [OSParameter(Description = "Dynatrace platform token with the openpipeline traces ingest scope.")] string token,
            [OSParameter(Description = "The service that produced the spans.")] ResourceInfo resource,
            [OSParameter(Description = "The finished spans.")] IEnumerable<SpanEntry> spans,
            [OSParameter(Description = "Redact sensitive attribute values. Defaults to true.")] bool? redact = null);

        [OSAction(Description = "Sends metric points to Dynatrace over OTLP. Counters use delta temporality.")]
        SendResult SendMetrics(
            [OSParameter(Description = "OTLP base URL, https://<environment-id>.live.dynatrace.com/api/v2/otlp")] string endpoint,
            [OSParameter(Description = "Dynatrace platform token with the openpipeline metrics ingest scope.")] string token,
            [OSParameter(Description = "The service that produced the metrics.")] ResourceInfo resource,
            [OSParameter(Description = "The metric points.")] IEnumerable<MetricPoint> points,
            [OSParameter(Description = "Redact sensitive attribute values. Defaults to true.")] bool? redact = null);

        [OSAction(Description = "Checks that the endpoint is reachable and the token is accepted, by sending an empty OTLP request for each signal. Sends no data.")]
        SendResult TestConnection(
            [OSParameter(Description = "OTLP base URL, https://<environment-id>.live.dynatrace.com/api/v2/otlp")] string endpoint,
            [OSParameter(Description = "Dynatrace platform token.")] string token);

        [OSAction(Description = "Lists the dashboards that can be imported from the repository. GitRef is latest (newest release tag), a tag, or a branch such as main.")]
        IEnumerable<CatalogEntry> ListDashboardCatalog(
            [OSParameter(Description = "latest, a tag, or a branch. Empty means latest.")] string? gitRef,
            out bool success,
            out string resolvedRef,
            out string message);

        [OSAction(Description = "Fetches one dashboard, verifies its checksum against the catalog and returns what an import would create, including every DQL query. Changes nothing.")]
        DashboardPreview PreviewDashboard(
            [OSParameter(Description = "latest, a tag, or a branch. Empty means latest.")] string? gitRef,
            [OSParameter(Description = "CatalogEntry.Id")] string dashboardId);

        [OSAction(Description = "Imports one dashboard into Dynatrace through the Document API. Verifies the checksum first. Updates the dashboard in place when it was imported before.")]
        ImportResult ImportDashboard(
            [OSParameter(Description = "Dynatrace platform URL, https://<environment-id>.apps.dynatrace.com")] string platformUrl,
            [OSParameter(Description = "Dynatrace platform token with document read and write scopes.")] string token,
            [OSParameter(Description = "latest, a tag, or a branch. Empty means latest.")] string? gitRef,
            [OSParameter(Description = "CatalogEntry.Id")] string dashboardId);
    }
}
