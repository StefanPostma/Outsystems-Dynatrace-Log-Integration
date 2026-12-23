using OutSystemsDynatrace.Connector.Http;

namespace OutSystemsDynatrace.Connector
{
    public partial class DynatraceConnector
    {
        public SendResult SendLogs(string endpoint, string token, ResourceInfo resource, IEnumerable<LogEntry> logs, bool? redact = null) =>
            OtlpSender.Default.SendLogs(endpoint, token, resource, logs, redact);

        public SendResult SendSpans(string endpoint, string token, ResourceInfo resource, IEnumerable<SpanEntry> spans, bool? redact = null) =>
            OtlpSender.Default.SendSpans(endpoint, token, resource, spans, redact);

        public SendResult SendMetrics(string endpoint, string token, ResourceInfo resource, IEnumerable<MetricPoint> points, bool? redact = null) =>
            OtlpSender.Default.SendMetrics(endpoint, token, resource, points, redact);

        public SendResult TestConnection(string endpoint, string token) =>
            OtlpSender.Default.TestConnection(endpoint, token);
    }
}
