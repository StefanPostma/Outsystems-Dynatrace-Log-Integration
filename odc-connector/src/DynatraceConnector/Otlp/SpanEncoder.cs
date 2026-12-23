using Google.Protobuf;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OpenTelemetry.Proto.Trace.V1;

namespace OutSystemsDynatrace.Connector.Otlp
{
    internal static class SpanEncoder
    {
        public static EncodeResult Encode(ResourceInfo resourceInfo, IEnumerable<SpanEntry>? entries, Redactor? redactor = null, int maxRequestBytes = Common.DefaultMaxRequestBytes)
        {
            redactor ??= Redactor.Default;
            var result = new EncodeResult();
            var spans = new List<Span>();
            foreach (var entry in entries ?? Enumerable.Empty<SpanEntry>())
            {
                var span = ToSpan(entry, redactor);
                if (span == null) result.Skipped++; else spans.Add(span);
            }
            if (spans.Count == 0) return result;

            var resource = Common.BuildResource(resourceInfo, redactor);
            var sizes = spans.Select(s => s.CalculateSize()).ToList();
            var batches = Common.Pack(sizes, Common.Budget(maxRequestBytes, resource), out var oversized);
            result.Skipped += oversized.Count;

            foreach (var batch in batches)
            {
                var scope = new ScopeSpans { Scope = Common.Scope() };
                foreach (var index in batch) scope.Spans.Add(spans[index]);
                var request = new ExportTraceServiceRequest();
                request.ResourceSpans.Add(new ResourceSpans { Resource = resource, ScopeSpans = { scope } });
                result.Batches.Add(new EncodedBatch(request.ToByteArray(), batch.Count));
            }
            return result;
        }

        /// <summary>Returns null when the span cannot be valid: bad ids or no name.</summary>
        internal static Span? ToSpan(SpanEntry entry, Redactor redactor)
        {
            if (string.IsNullOrWhiteSpace(entry.Name)) return null;
            if (!Hex.TryParseId(entry.TraceId, 16, out var traceId)) return null;
            if (!Hex.TryParseId(entry.SpanId, 8, out var spanId)) return null;

            var start = Common.ToUnixNano(entry.StartTime);
            var end = Common.ToUnixNano(entry.EndTime);
            if (end < start) end = start;

            var span = new Span
            {
                TraceId = traceId,
                SpanId = spanId,
                Name = entry.Name,
                Kind = MapKind(entry.Kind),
                StartTimeUnixNano = start,
                EndTimeUnixNano = end,
            };
            if (Hex.TryParseId(entry.ParentSpanId, 8, out var parent)) span.ParentSpanId = parent;

            var code = (entry.StatusCode ?? string.Empty).Trim().ToLowerInvariant();
            if (code == "ok") span.Status = new Status { Code = Status.Types.StatusCode.Ok };
            else if (code == "error") span.Status = new Status { Code = Status.Types.StatusCode.Error, Message = entry.StatusMessage ?? string.Empty };

            Common.AddAttributes(entry.Attributes, span.Attributes, redactor);
            return span;
        }

        private static Span.Types.SpanKind MapKind(string? kind) => (kind ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "server" => Span.Types.SpanKind.Server,
            "client" => Span.Types.SpanKind.Client,
            "producer" => Span.Types.SpanKind.Producer,
            "consumer" => Span.Types.SpanKind.Consumer,
            _ => Span.Types.SpanKind.Internal,
        };
    }
}
