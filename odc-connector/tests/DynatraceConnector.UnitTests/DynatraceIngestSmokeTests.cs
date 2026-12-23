using System.Net.Http.Headers;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OutSystemsDynatrace.Connector.Otlp;
using Xunit;

namespace OutSystemsDynatrace.Connector.UnitTests
{
    /// <summary>
    /// Sends one log, span and metric to a real Dynatrace tenant through the library's encoders.
    /// Skipped unless DT_OTLP_ENDPOINT (the .../api/v2/otlp base URL) and DT_TOKEN (a platform token
    /// with the openpipeline logs, traces and metrics ingest scopes) are set. Never put the token in the repo.
    /// DT_TEST_RUN_ID (optional) is added as the attribute test.run.id so the data can be found with DQL.
    /// </summary>
    public class DynatraceIngestSmokeTests
    {
        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

        private static (string Endpoint, string Token, string RunId) Config()
        {
            var endpoint = Environment.GetEnvironmentVariable("DT_OTLP_ENDPOINT");
            var token = Environment.GetEnvironmentVariable("DT_TOKEN");
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(endpoint) && !string.IsNullOrWhiteSpace(token), "DT_OTLP_ENDPOINT and DT_TOKEN are not set.");
            var runId = Environment.GetEnvironmentVariable("DT_TEST_RUN_ID") ?? Guid.NewGuid().ToString("N");
            return (endpoint!.TrimEnd('/'), token!, runId);
        }

        private static async Task<byte[]> Post(string endpoint, string token, string path, byte[] payload)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, $"{endpoint}/{path}") { Content = new ByteArrayContent(payload) };
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            using var response = await Http.SendAsync(request, TestContext.Current.CancellationToken);
            var body = await response.Content.ReadAsByteArrayAsync(TestContext.Current.CancellationToken);
            Assert.True(response.IsSuccessStatusCode, $"{path} returned {(int)response.StatusCode}");
            return body;
        }

        [Fact]
        public async Task Logs_spans_and_metrics_are_accepted_by_dynatrace()
        {
            var (endpoint, token, runId) = Config();
            var now = DateTime.UtcNow;
            var traceContext = TraceparentHelper.Create(sampled: true);
            var resource = new ResourceInfo
            {
                ServiceName = "odc-connector-smoketest",
                ServiceVersion = "0.1.0",
                DeploymentEnvironment = "test",
                Attributes = new[] { new TelemetryAttribute { Key = "test.run.id", Value = runId } },
            };
            var runAttribute = new[] { new TelemetryAttribute { Key = "test.run.id", Value = runId } };

            // logs
            var logs = LogEncoder.Encode(resource, new[]
            {
                new LogEntry { Timestamp = now, Severity = "Information", Body = "smoke test log", TraceId = traceContext.TraceId, SpanId = traceContext.SpanId, Attributes = runAttribute },
                new LogEntry { Timestamp = now, Severity = "Error", Body = "smoke test error log", Attributes = runAttribute },
            });
            Assert.Equal(2, logs.Accepted);
            foreach (var batch in logs.Batches)
            {
                var response = ExportLogsServiceResponse.Parser.ParseFrom(await Post(endpoint, token, "v1/logs", batch.Payload));
                Assert.Equal(0, response.PartialSuccess?.RejectedLogRecords ?? 0);
            }

            // traces
            var spans = SpanEncoder.Encode(resource, new[]
            {
                new SpanEntry
                {
                    TraceId = traceContext.TraceId, SpanId = traceContext.SpanId, Name = "smoke test span", Kind = "server",
                    StartTime = now.AddMilliseconds(-200), EndTime = now, StatusCode = "ok", Attributes = runAttribute,
                },
            });
            Assert.Equal(1, spans.Accepted);
            foreach (var batch in spans.Batches)
            {
                var response = ExportTraceServiceResponse.Parser.ParseFrom(await Post(endpoint, token, "v1/traces", batch.Payload));
                Assert.Equal(0, response.PartialSuccess?.RejectedSpans ?? 0);
            }

            // metrics (the counter uses delta temporality)
            var metrics = MetricEncoder.Encode(resource, new[]
            {
                new MetricPoint { Name = "odc.connector.smoketest.gauge", Kind = "gauge", Unit = "1", Value = 42, Time = now, Attributes = runAttribute },
                new MetricPoint { Name = "odc.connector.smoketest.count", Kind = "counter", Unit = "1", Value = 3, StartTime = now.AddSeconds(-30), Time = now, Attributes = runAttribute },
            });
            Assert.Equal(2, metrics.Accepted);
            foreach (var batch in metrics.Batches)
            {
                var response = ExportMetricsServiceResponse.Parser.ParseFrom(await Post(endpoint, token, "v1/metrics", batch.Payload));
                Assert.Equal(0, response.PartialSuccess?.RejectedDataPoints ?? 0);
            }
        }

        [Fact]
        public void Public_actions_send_and_test_connection_against_dynatrace()
        {
            var (endpoint, token, runId) = Config();
            var sut = new DynatraceConnector();
            var now = DateTime.UtcNow;
            var tc = sut.NewTraceContext(true);
            var attrs = new[] { new TelemetryAttribute { Key = "test.run.id", Value = runId }, new TelemetryAttribute { Key = "password", Value = "hunter2" } };
            var resource = new ResourceInfo { ServiceName = "odc-connector-smoketest", DeploymentEnvironment = "test" };

            var test = sut.TestConnection(endpoint, token);
            Assert.True(test.Success, test.Message);
            var logs = sut.SendLogs(endpoint, token, resource, new[] { new LogEntry { Timestamp = now, Severity = "Warning", Body = "public action log", TraceId = tc.TraceId, SpanId = tc.SpanId, Attributes = attrs } });
            Assert.True(logs.Success, logs.Message);
            var spans = sut.SendSpans(endpoint, token, resource, new[] { new SpanEntry { TraceId = tc.TraceId, SpanId = tc.SpanId, Name = "public action span", Kind = "server", StartTime = now.AddMilliseconds(-50), EndTime = now, StatusCode = "ok", Attributes = attrs } });
            Assert.True(spans.Success, spans.Message);
            var metrics = sut.SendMetrics(endpoint, token, resource, new[] { new MetricPoint { Name = "odc.connector.smoketest.public", Kind = "gauge", Value = 7, Time = now, Attributes = attrs } });
            Assert.True(metrics.Success, metrics.Message);
            var bad = sut.TestConnection(endpoint, "dt0s16.INVALID.INVALID");
            Assert.False(bad.Success);
            Assert.DoesNotContain("INVALID.INVALID", bad.Message);
        }
    }
}
