// OWNER: transport agent. Replace the NotImplementedException bodies; keep signatures identical to IDynatraceConnector.
namespace OutSystemsDynatrace.Connector
{
    public partial class DynatraceConnector
    {
        public SendResult SendLogs(string endpoint, string token, ResourceInfo resource, IEnumerable<LogEntry> logs, bool? redact = null) => throw new NotImplementedException();
        public SendResult SendSpans(string endpoint, string token, ResourceInfo resource, IEnumerable<SpanEntry> spans, bool? redact = null) => throw new NotImplementedException();
        public SendResult SendMetrics(string endpoint, string token, ResourceInfo resource, IEnumerable<MetricPoint> points, bool? redact = null) => throw new NotImplementedException();
        public SendResult TestConnection(string endpoint, string token) => throw new NotImplementedException();
    }
}
