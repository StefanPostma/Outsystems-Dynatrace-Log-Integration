using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OpenTelemetry.Proto.Logs.V1;
using OpenTelemetry.Proto.Metrics.V1;
using OpenTelemetry.Proto.Trace.V1;
using OutSystemsDynatrace.Connector.Otlp;
using Xunit;

namespace OutSystemsDynatrace.Connector.UnitTests
{
    public class EncoderTests
    {
        private const string TraceId = "4bf92f3577b34da6a3ce929d0e0e4736";
        private const string SpanId = "00f067aa0ba902b7";
        private static readonly DateTime T0 = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        private static readonly ResourceInfo Res = new()
        {
            ServiceName = "OrdersApp",
            ServiceVersion = "12",
            DeploymentEnvironment = "Development",
            Attributes = new[] { new TelemetryAttribute { Key = "outsystems.asset.key", Value = "abc" } },
        };

        private static string? Attr(IEnumerable<OpenTelemetry.Proto.Common.V1.KeyValue> list, string key) =>
            list.FirstOrDefault(a => a.Key == key)?.Value.StringValue;

        // ---------- logs ----------

        [Fact]
        public void Log_roundtrips_fields_and_resource()
        {
            var entry = new LogEntry
            {
                Timestamp = T0, Severity = "Warning", Body = "disk almost full", TraceId = TraceId, SpanId = SpanId,
                Attributes = new[] { new TelemetryAttribute { Key = "code.function", Value = "Save" } },
            };
            var result = LogEncoder.Encode(Res, new[] { entry });

            Assert.Single(result.Batches);
            Assert.Equal(1, result.Accepted);
            var request = ExportLogsServiceRequest.Parser.ParseFrom(result.Batches[0].Payload);
            var resource = request.ResourceLogs[0].Resource;
            Assert.Equal("OrdersApp", Attr(resource.Attributes, "service.name"));
            Assert.Equal("12", Attr(resource.Attributes, "service.version"));
            Assert.Equal("Development", Attr(resource.Attributes, "deployment.environment"));
            Assert.Equal("abc", Attr(resource.Attributes, "outsystems.asset.key"));

            var record = request.ResourceLogs[0].ScopeLogs[0].LogRecords[0];
            Assert.Equal(SeverityNumber.Warn, record.SeverityNumber);
            Assert.Equal("Warning", record.SeverityText);
            Assert.Equal("disk almost full", record.Body.StringValue);
            Assert.Equal(1_798_020_000_000_000_000UL, record.TimeUnixNano);
            Assert.Equal(TraceId, Hex.ToHex(record.TraceId.ToByteArray()));
            Assert.Equal(SpanId, Hex.ToHex(record.SpanId.ToByteArray()));
            Assert.Equal("Save", Attr(record.Attributes, "code.function"));
        }

        [Theory]
        [InlineData("trace", SeverityNumber.Trace)]
        [InlineData("Verbose", SeverityNumber.Trace)]
        [InlineData("debug", SeverityNumber.Debug)]
        [InlineData("Information", SeverityNumber.Info)]
        [InlineData("INFO", SeverityNumber.Info)]
        [InlineData("warn", SeverityNumber.Warn)]
        [InlineData("Error", SeverityNumber.Error)]
        [InlineData("Critical", SeverityNumber.Fatal)]
        [InlineData("whatever", SeverityNumber.Unspecified)]
        [InlineData(null, SeverityNumber.Unspecified)]
        public void Severity_mapping(string? text, SeverityNumber expected) =>
            Assert.Equal(expected, Common.MapSeverity(text).Number);

        [Fact]
        public void Log_invalid_ids_are_dropped_not_fatal()
        {
            var entry = new LogEntry { Timestamp = T0, Body = "x", TraceId = "not-hex", SpanId = SpanId };
            var record = LogEncoder.ToRecord(entry, Redactor.Default);
            Assert.Equal(0, record.TraceId.Length);
            Assert.Equal(0, record.SpanId.Length); // a span id without a valid trace id is dropped too
        }

        [Fact]
        public void Attributes_are_typed_with_string_fallback()
        {
            var entry = new LogEntry
            {
                Timestamp = T0, Body = "x",
                Attributes = new[]
                {
                    new TelemetryAttribute { Key = "n", Value = "42", ValueType = "int" },
                    new TelemetryAttribute { Key = "d", Value = "3.5", ValueType = "double" },
                    new TelemetryAttribute { Key = "b", Value = "true", ValueType = "bool" },
                    new TelemetryAttribute { Key = "bad", Value = "abc", ValueType = "int" },
                    new TelemetryAttribute { Key = "plain", Value = "v" },
                    new TelemetryAttribute { Key = "", Value = "ignored" },
                },
            };
            var record = LogEncoder.ToRecord(entry, Redactor.None);
            Assert.Equal(42L, record.Attributes.First(a => a.Key == "n").Value.IntValue);
            Assert.Equal(3.5, record.Attributes.First(a => a.Key == "d").Value.DoubleValue);
            Assert.True(record.Attributes.First(a => a.Key == "b").Value.BoolValue);
            Assert.Equal("abc", record.Attributes.First(a => a.Key == "bad").Value.StringValue);
            Assert.Equal("v", record.Attributes.First(a => a.Key == "plain").Value.StringValue);
            Assert.DoesNotContain(record.Attributes, a => a.Key == "");
        }

        [Fact]
        public void Sensitive_attribute_values_are_redacted_by_default()
        {
            var entry = new LogEntry
            {
                Timestamp = T0, Body = "login",
                Attributes = new[]
                {
                    new TelemetryAttribute { Key = "http.request.header.Authorization", Value = "Bearer abc" },
                    new TelemetryAttribute { Key = "user.id", Value = "u1" },
                },
            };
            var record = LogEncoder.ToRecord(entry, Redactor.Default);
            Assert.Equal("[redacted]", Attr(record.Attributes, "http.request.header.Authorization"));
            Assert.Equal("u1", Attr(record.Attributes, "user.id"));
        }

        [Fact]
        public void Resource_extra_attributes_cannot_override_reserved_keys()
        {
            var info = new ResourceInfo
            {
                ServiceName = "A",
                Attributes = new[] { new TelemetryAttribute { Key = "service.name", Value = "evil" } },
            };
            var resource = Common.BuildResource(info, Redactor.Default);
            Assert.Single(resource.Attributes, a => a.Key == "service.name");
            Assert.Equal("A", Attr(resource.Attributes, "service.name"));
        }

        [Fact]
        public void Empty_service_name_falls_back_to_unknown_service()
        {
            var resource = Common.BuildResource(new ResourceInfo(), Redactor.Default);
            Assert.Equal("unknown_service", Attr(resource.Attributes, "service.name"));
        }

        [Fact]
        public void No_entries_gives_no_batches()
        {
            Assert.Empty(LogEncoder.Encode(Res, null).Batches);
            Assert.Empty(LogEncoder.Encode(Res, Array.Empty<LogEntry>()).Batches);
        }

        [Fact]
        public void Large_log_sets_are_split_under_the_limit()
        {
            var body = new string('x', 10_000);
            var entries = Enumerable.Range(0, 500).Select(i => new LogEntry { Timestamp = T0.AddSeconds(i), Body = body }).ToList();
            const int limit = 1_000_000;
            var result = LogEncoder.Encode(Res, entries, Redactor.Default, limit);

            Assert.True(result.Batches.Count > 1);
            Assert.Equal(500, result.Accepted);
            Assert.Equal(0, result.Skipped);
            Assert.All(result.Batches, b => Assert.True(b.Payload.Length <= limit, $"batch was {b.Payload.Length} bytes"));
        }

        [Fact]
        public void A_single_record_larger_than_the_limit_is_skipped()
        {
            var entries = new[]
            {
                new LogEntry { Timestamp = T0, Body = new string('x', 5_000) },
                new LogEntry { Timestamp = T0, Body = "small" },
            };
            var result = LogEncoder.Encode(Res, entries, Redactor.Default, 2_000);
            Assert.Equal(1, result.Skipped);
            Assert.Equal(1, result.Accepted);
        }

        [Fact]
        public void Timestamps_before_the_epoch_become_zero_and_local_is_converted()
        {
            Assert.Equal(0UL, Common.ToUnixNano(new DateTime(1960, 1, 1)));
            var local = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Local);
            Assert.Equal((ulong)new DateTimeOffset(local).ToUnixTimeSeconds() * 1_000_000_000UL, Common.ToUnixNano(local));
            // Unspecified kind (what ODC supplies) is read as UTC.
            Assert.Equal(1_798_020_000_000_000_000UL, Common.ToUnixNano(new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Unspecified)));
        }

        // ---------- spans ----------

        [Fact]
        public void Span_roundtrips_kind_status_and_parent()
        {
            var span = new SpanEntry
            {
                TraceId = TraceId, SpanId = SpanId, ParentSpanId = "b7ad6b7169203331", Name = "GET /orders", Kind = "Server",
                StartTime = T0, EndTime = T0.AddMilliseconds(250), StatusCode = "error", StatusMessage = "boom",
                Attributes = new[] { new TelemetryAttribute { Key = "http.response.status_code", Value = "500", ValueType = "int" } },
            };
            var result = SpanEncoder.Encode(Res, new[] { span });
            var request = ExportTraceServiceRequest.Parser.ParseFrom(result.Batches[0].Payload);
            var parsed = request.ResourceSpans[0].ScopeSpans[0].Spans[0];

            Assert.Equal("GET /orders", parsed.Name);
            Assert.Equal(Span.Types.SpanKind.Server, parsed.Kind);
            Assert.Equal(Status.Types.StatusCode.Error, parsed.Status.Code);
            Assert.Equal("boom", parsed.Status.Message);
            Assert.Equal("b7ad6b7169203331", Hex.ToHex(parsed.ParentSpanId.ToByteArray()));
            Assert.Equal(250_000_000UL, parsed.EndTimeUnixNano - parsed.StartTimeUnixNano);
            Assert.Equal(500L, parsed.Attributes[0].Value.IntValue);
        }

        [Fact]
        public void Span_without_valid_ids_or_name_is_skipped()
        {
            var good = new SpanEntry { TraceId = TraceId, SpanId = SpanId, Name = "ok", StartTime = T0, EndTime = T0 };
            var spans = new[]
            {
                good,
                good with { TraceId = "00000000000000000000000000000000" },
                good with { SpanId = "short" },
                good with { Name = " " },
            };
            var result = SpanEncoder.Encode(Res, spans);
            Assert.Equal(1, result.Accepted);
            Assert.Equal(3, result.Skipped);
        }

        [Fact]
        public void Span_end_before_start_is_clamped_and_unknown_status_is_unset()
        {
            var span = SpanEncoder.ToSpan(new SpanEntry
            {
                TraceId = TraceId, SpanId = SpanId, Name = "n", StartTime = T0, EndTime = T0.AddSeconds(-5), StatusCode = "weird", StatusMessage = "ignored",
            }, Redactor.Default)!;
            Assert.Equal(span.StartTimeUnixNano, span.EndTimeUnixNano);
            Assert.Null(span.Status);
            Assert.Equal(Span.Types.SpanKind.Internal, span.Kind);
        }

        // ---------- metrics ----------

        [Fact]
        public void Gauge_and_delta_counters_are_encoded_correctly()
        {
            var points = new[]
            {
                new MetricPoint { Name = "queue.depth", Kind = "gauge", Value = 7, Time = T0, Unit = "1" },
                new MetricPoint { Name = "orders.created", Kind = "counter", Value = 3, StartTime = T0.AddSeconds(-60), Time = T0 },
                new MetricPoint { Name = "orders.open", Kind = "updowncounter", Value = -1, Time = T0 },
            };
            var result = MetricEncoder.Encode(Res, points);
            var request = ExportMetricsServiceRequest.Parser.ParseFrom(result.Batches[0].Payload);
            var metrics = request.ResourceMetrics[0].ScopeMetrics[0].Metrics.ToDictionary(m => m.Name);

            Assert.Equal(7, metrics["queue.depth"].Gauge.DataPoints[0].AsDouble);
            Assert.Equal("1", metrics["queue.depth"].Unit);

            var counter = metrics["orders.created"].Sum;
            Assert.Equal(AggregationTemporality.Delta, counter.AggregationTemporality);
            Assert.True(counter.IsMonotonic);
            Assert.Equal(60_000_000_000UL, counter.DataPoints[0].TimeUnixNano - counter.DataPoints[0].StartTimeUnixNano);

            var updown = metrics["orders.open"].Sum;
            Assert.Equal(AggregationTemporality.Delta, updown.AggregationTemporality);
            Assert.False(updown.IsMonotonic);
        }

        [Fact]
        public void Points_with_the_same_identity_share_one_metric()
        {
            var points = Enumerable.Range(0, 5).Select(i => new MetricPoint
            {
                Name = "latency", Kind = "gauge", Unit = "ms", Value = i, Time = T0.AddSeconds(i),
                Attributes = new[] { new TelemetryAttribute { Key = "route", Value = "/a" } },
            }).ToList();
            var result = MetricEncoder.Encode(Res, points);
            var metrics = ExportMetricsServiceRequest.Parser.ParseFrom(result.Batches[0].Payload).ResourceMetrics[0].ScopeMetrics[0].Metrics;
            Assert.Single(metrics);
            Assert.Equal(5, metrics[0].Gauge.DataPoints.Count);
            Assert.Equal(5, result.Accepted);
        }

        [Fact]
        public void Invalid_metric_points_are_skipped()
        {
            var good = new MetricPoint { Name = "m", Kind = "gauge", Value = 1, Time = T0 };
            var result = MetricEncoder.Encode(Res, new[]
            {
                good,
                good with { Name = "" },
                good with { Kind = "histogram" },
                good with { Value = double.NaN },
                good with { Value = double.PositiveInfinity },
            });
            Assert.Equal(1, result.Accepted);
            Assert.Equal(4, result.Skipped);
        }

        // ---------- traceparent ----------

        [Fact]
        public void New_trace_context_is_well_formed_and_parses_back()
        {
            var context = TraceparentHelper.Create(sampled: true);
            Assert.Matches("^00-[0-9a-f]{32}-[0-9a-f]{16}-01$", context.Traceparent);
            Assert.True(TraceparentHelper.TryParse(context.Traceparent, out var trace, out var span, out var sampled));
            Assert.Equal(context.TraceId, trace);
            Assert.Equal(context.SpanId, span);
            Assert.True(sampled);
            Assert.EndsWith("-00", TraceparentHelper.Create(false).Traceparent);
            Assert.NotEqual(TraceparentHelper.Create(true).TraceId, TraceparentHelper.Create(true).TraceId);
        }

        [Theory]
        [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01", true, true)]
        [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-00", true, false)]
        [InlineData("00-4BF92F3577B34DA6A3CE929D0E0E4736-00F067AA0BA902B7-01", true, true)] // normalized to lowercase
        [InlineData("cc-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01-extra", true, true)] // future version
        [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01-extra", false, false)] // version 00 is exactly 4 fields
        [InlineData("ff-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-01", false, false)]
        [InlineData("00-00000000000000000000000000000000-00f067aa0ba902b7-01", false, false)]
        [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-0000000000000000-01", false, false)]
        [InlineData("00-4bf92f3577b34da6a3ce929d0e0e473-00f067aa0ba902b7-01", false, false)]
        [InlineData("00-4bf92f3577b34da6a3ce929d0e0e4736-00f067aa0ba902b7-1", false, false)]
        [InlineData("garbage", false, false)]
        [InlineData("", false, false)]
        [InlineData(null, false, false)]
        public void Traceparent_parsing(string? header, bool valid, bool expectedSampled)
        {
            Assert.Equal(valid, TraceparentHelper.TryParse(header, out var trace, out var span, out var sampled));
            if (!valid) { Assert.Equal(string.Empty, trace); Assert.Equal(string.Empty, span); }
            else Assert.Equal(expectedSampled, sampled);
        }

        [Fact]
        public void Public_actions_delegate_to_the_helpers()
        {
            IDynatraceConnector connector = new DynatraceConnector();
            var context = connector.NewTraceContext();
            Assert.True(context.Sampled);
            connector.ParseTraceparent(context.Traceparent, out var valid, out var trace, out var span, out var sampled);
            Assert.True(valid);
            Assert.Equal(context.TraceId, trace);
            Assert.Equal(context.SpanId, span);
            Assert.True(sampled);
            connector.ParseTraceparent("nope", out valid, out _, out _, out _);
            Assert.False(valid);
        }
    }
}
