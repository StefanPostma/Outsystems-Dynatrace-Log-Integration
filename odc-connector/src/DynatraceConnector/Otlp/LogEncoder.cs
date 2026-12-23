using Google.Protobuf;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Common.V1;
using OpenTelemetry.Proto.Logs.V1;

namespace OutSystemsDynatrace.Connector.Otlp
{
    internal static class LogEncoder
    {
        public static EncodeResult Encode(ResourceInfo resourceInfo, IEnumerable<LogEntry>? entries, Redactor? redactor = null, int maxRequestBytes = Common.DefaultMaxRequestBytes)
        {
            redactor ??= Redactor.Default;
            var result = new EncodeResult();
            var records = (entries ?? Enumerable.Empty<LogEntry>()).Select(e => ToRecord(e, redactor)).ToList();
            if (records.Count == 0) return result;

            var resource = Common.BuildResource(resourceInfo, redactor);
            var sizes = records.Select(r => r.CalculateSize()).ToList();
            var batches = Common.Pack(sizes, Common.Budget(maxRequestBytes, resource), out var oversized);
            result.Skipped += oversized.Count;

            foreach (var batch in batches)
            {
                var scope = new ScopeLogs { Scope = Common.Scope() };
                foreach (var index in batch) scope.LogRecords.Add(records[index]);
                var request = new ExportLogsServiceRequest();
                request.ResourceLogs.Add(new ResourceLogs { Resource = resource, ScopeLogs = { scope } });
                result.Batches.Add(new EncodedBatch(request.ToByteArray(), batch.Count));
            }
            return result;
        }

        internal static LogRecord ToRecord(LogEntry entry, Redactor redactor)
        {
            var (number, text) = Common.MapSeverity(entry.Severity);
            var nano = Common.ToUnixNano(entry.Timestamp);
            var record = new LogRecord
            {
                TimeUnixNano = nano,
                ObservedTimeUnixNano = nano,
                SeverityNumber = number,
                SeverityText = text,
                Body = new AnyValue { StringValue = entry.Body ?? string.Empty },
            };
            if (Hex.TryParseId(entry.TraceId, 16, out var traceId)) record.TraceId = traceId;
            if (record.TraceId.Length > 0 && Hex.TryParseId(entry.SpanId, 8, out var spanId)) record.SpanId = spanId;
            Common.AddAttributes(entry.Attributes, record.Attributes, redactor);
            return record;
        }
    }
}
