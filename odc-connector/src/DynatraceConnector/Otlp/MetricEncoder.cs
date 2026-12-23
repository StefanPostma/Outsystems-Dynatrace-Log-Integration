using Google.Protobuf;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Metrics.V1;

namespace OutSystemsDynatrace.Connector.Otlp
{
    internal static class MetricEncoder
    {
        private const int MaxPointsPerMetric = 2000;

        public static EncodeResult Encode(ResourceInfo resourceInfo, IEnumerable<MetricPoint>? points, Redactor? redactor = null, int maxRequestBytes = Common.DefaultMaxRequestBytes)
        {
            redactor ??= Redactor.Default;
            var result = new EncodeResult();
            var metrics = new List<(Metric Metric, int Points)>();

            var valid = new List<MetricPoint>();
            foreach (var point in points ?? Enumerable.Empty<MetricPoint>())
            {
                var kind = (point.Kind ?? string.Empty).Trim().ToLowerInvariant();
                var knownKind = kind is "gauge" or "counter" or "updowncounter";
                if (string.IsNullOrWhiteSpace(point.Name) || !knownKind || !double.IsFinite(point.Value)) result.Skipped++;
                else valid.Add(point);
            }

            var groups = valid.GroupBy(p => (p.Name, Unit: p.Unit ?? string.Empty, Description: p.Description ?? string.Empty, Kind: p.Kind!.Trim().ToLowerInvariant()));
            foreach (var group in groups)
            {
                foreach (var chunk in group.Chunk(MaxPointsPerMetric))
                {
                    var metric = new Metric { Name = group.Key.Name, Unit = group.Key.Unit, Description = group.Key.Description };
                    var dataPoints = chunk.Select(p => ToDataPoint(p, redactor)).ToList();
                    if (group.Key.Kind == "gauge")
                    {
                        metric.Gauge = new Gauge();
                        metric.Gauge.DataPoints.AddRange(dataPoints);
                    }
                    else
                    {
                        // Dynatrace only accepts delta temporality for sums.
                        metric.Sum = new Sum
                        {
                            AggregationTemporality = AggregationTemporality.Delta,
                            IsMonotonic = group.Key.Kind == "counter",
                        };
                        metric.Sum.DataPoints.AddRange(dataPoints);
                    }
                    metrics.Add((metric, dataPoints.Count));
                }
            }
            if (metrics.Count == 0) return result;

            var resource = Common.BuildResource(resourceInfo, redactor);
            var sizes = metrics.Select(m => m.Metric.CalculateSize()).ToList();
            var batches = Common.Pack(sizes, Common.Budget(maxRequestBytes, resource), out var oversized);
            result.Skipped += oversized.Sum(i => metrics[i].Points);

            foreach (var batch in batches)
            {
                var scope = new ScopeMetrics { Scope = Common.Scope() };
                foreach (var index in batch) scope.Metrics.Add(metrics[index].Metric);
                var request = new ExportMetricsServiceRequest();
                request.ResourceMetrics.Add(new ResourceMetrics { Resource = resource, ScopeMetrics = { scope } });
                result.Batches.Add(new EncodedBatch(request.ToByteArray(), batch.Sum(i => metrics[i].Points)));
            }
            return result;
        }

        private static NumberDataPoint ToDataPoint(MetricPoint point, Redactor redactor)
        {
            var time = Common.ToUnixNano(point.Time);
            var start = point.StartTime == default ? time : Common.ToUnixNano(point.StartTime);
            var dataPoint = new NumberDataPoint
            {
                TimeUnixNano = time,
                StartTimeUnixNano = Math.Min(start, time),
                AsDouble = point.Value,
            };
            Common.AddAttributes(point.Attributes, dataPoint.Attributes, redactor);
            return dataPoint;
        }
    }
}
