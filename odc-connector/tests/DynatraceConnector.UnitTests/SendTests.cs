using System.Net;
using System.Net.Http.Headers;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OutSystemsDynatrace.Connector.Http;
using Xunit;
using Google.Protobuf;

namespace OutSystemsDynatrace.Connector.UnitTests
{
    public class SendTests
    {
        private const string Token = "dt0c01.SECRETSECRET.TOPSECRETVALUE";
        private const string Endpoint = "https://abc12345.live.dynatrace.com/api/v2/otlp";
        private static readonly DateTime T0 = new(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        private static readonly ResourceInfo Res = new() { ServiceName = "Orders" };

        private sealed record Captured(string Url, string? Auth, string? ContentType, int Length);

        private sealed class FakeHandler : HttpMessageHandler
        {
            public readonly List<Captured> Requests = new();
            public readonly Queue<Func<HttpResponseMessage>> Script = new();
            public Func<HttpResponseMessage> Fallback = () => new HttpResponseMessage(HttpStatusCode.OK);

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                var body = request.Content == null ? Array.Empty<byte>() : await request.Content.ReadAsByteArrayAsync(ct);
                Requests.Add(new Captured(request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(),
                    request.Content?.Headers.ContentType?.ToString(), body.Length));
                var f = Script.Count > 0 ? Script.Dequeue() : Fallback;
                return f();
            }
        }

        private sealed class Rig
        {
            public readonly FakeHandler Handler = new();
            public readonly List<TimeSpan> Delays = new();
            public TimeSpan Offset = TimeSpan.Zero;
            public readonly OtlpSender Sender;

            public Rig(Action<SenderOptions>? tweak = null)
            {
                var o = new SenderOptions
                {
                    Random = () => 1.0,
                    Delay = d => { Delays.Add(d); Offset += d; return Task.CompletedTask; },
                    Clock = sw => sw.Elapsed + Offset,
                };
                tweak?.Invoke(o);
                Sender = new OtlpSender(o, new HttpClient(Handler));
            }
        }

        private static HttpResponseMessage Status(HttpStatusCode c) => new(c);
        private static HttpResponseMessage Ok(byte[] body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };

        private static List<LogEntry> Logs(int n, string body = "hello") =>
            Enumerable.Range(0, n).Select(i => new LogEntry { Timestamp = T0, Severity = "INFO", Body = body + i }).ToList();
        private static List<SpanEntry> Spans(int n) =>
            Enumerable.Range(0, n).Select(i => new SpanEntry
            {
                TraceId = "4bf92f3577b34da6a3ce929d0e0e4736", SpanId = "00f067aa0ba902b" + (i % 10), Name = "op" + i, Kind = "SERVER",
                StartTime = T0, EndTime = T0.AddMilliseconds(5), StatusCode = "OK",
            }).ToList();
        private static List<MetricPoint> Points(int n) =>
            Enumerable.Range(0, n).Select(i => new MetricPoint { Name = "m" + i, Kind = "GAUGE", Value = i, Time = T0, StartTime = T0 }).ToList();

        // ---------- success + request shape ----------

        [Fact]
        public void Logs_success_sends_expected_request()
        {
            var r = new Rig();
            var res = r.Sender.SendLogs(Endpoint + "/", Token, Res, Logs(3), null);
            Assert.True(res.Success);
            Assert.Equal(3, res.Accepted);
            Assert.Equal(0, res.Rejected);
            Assert.Equal(1, res.Attempts);
            Assert.Equal(200, res.HttpStatus);
            var req = Assert.Single(r.Handler.Requests);
            Assert.Equal(Endpoint + "/v1/logs", req.Url);
            Assert.Equal("Bearer " + Token, req.Auth);
            Assert.Equal("application/x-protobuf", req.ContentType);
            Assert.True(req.Length > 0);
        }

        [Fact]
        public void Spans_and_metrics_success_use_their_paths()
        {
            var r = new Rig();
            Assert.True(r.Sender.SendSpans(Endpoint, Token, Res, Spans(2), true).Success);
            Assert.True(r.Sender.SendMetrics(Endpoint, Token, Res, Points(2), false).Success);
            Assert.Equal(Endpoint + "/v1/traces", r.Handler.Requests[0].Url);
            Assert.Equal(Endpoint + "/v1/metrics", r.Handler.Requests[1].Url);
        }

        // ---------- partial success ----------

        [Fact]
        public void Partial_success_is_reported_per_signal()
        {
            var r = new Rig();
            r.Handler.Script.Enqueue(() => Ok(new ExportLogsServiceResponse { PartialSuccess = new ExportLogsPartialSuccess { RejectedLogRecords = 2 } }.ToByteArray()));
            var logs = r.Sender.SendLogs(Endpoint, Token, Res, Logs(5), null);
            Assert.False(logs.Success);
            Assert.Equal(3, logs.Accepted);
            Assert.Equal(2, logs.Rejected);

            r.Handler.Script.Enqueue(() => Ok(new ExportTraceServiceResponse { PartialSuccess = new ExportTracePartialSuccess { RejectedSpans = 1 } }.ToByteArray()));
            var spans = r.Sender.SendSpans(Endpoint, Token, Res, Spans(4), null);
            Assert.Equal(3, spans.Accepted); Assert.Equal(1, spans.Rejected);

            r.Handler.Script.Enqueue(() => Ok(new ExportMetricsServiceResponse { PartialSuccess = new ExportMetricsPartialSuccess { RejectedDataPoints = 4 } }.ToByteArray()));
            var m = r.Sender.SendMetrics(Endpoint, Token, Res, Points(4), null);
            Assert.Equal(0, m.Accepted); Assert.Equal(4, m.Rejected);
        }

        [Fact]
        public void Garbage_success_body_is_treated_as_full_accept()
        {
            var r = new Rig();
            r.Handler.Script.Enqueue(() => Ok(new byte[] { 0xFF, 0xFF, 0xFF }));
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(2), null);
            Assert.True(res.Success); Assert.Equal(2, res.Accepted);
        }

        // ---------- retry ----------

        [Theory]
        [InlineData(429)] [InlineData(502)] [InlineData(503)] [InlineData(504)] [InlineData(500)]
        public void Retries_then_succeeds(int code)
        {
            var r = new Rig();
            r.Handler.Script.Enqueue(() => Status((HttpStatusCode)code));
            r.Handler.Script.Enqueue(() => Status((HttpStatusCode)code));
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(2), null);
            Assert.True(res.Success);
            Assert.Equal(3, res.Attempts);
            Assert.Equal(2, r.Delays.Count);
            Assert.True(r.Delays[1] > r.Delays[0]); // exponential
        }

        [Fact]
        public void Network_error_is_retried()
        {
            var r = new Rig();
            r.Handler.Script.Enqueue(() => throw new HttpRequestException("boom " + Token));
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(1), null);
            Assert.True(res.Success); Assert.Equal(2, res.Attempts);
        }

        [Fact]
        public void Retry_exhaustion_rejects_batch()
        {
            var r = new Rig();
            r.Handler.Fallback = () => Status(HttpStatusCode.ServiceUnavailable);
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(3), null);
            Assert.False(res.Success);
            Assert.Equal(4, res.Attempts);
            Assert.Equal(3, res.Rejected);
            Assert.Equal(0, res.Accepted);
            Assert.Equal(503, res.HttpStatus);
            Assert.Contains("gave up", res.Message);
        }

        [Fact]
        public void Network_error_exhaustion_reports_status_zero()
        {
            var r = new Rig();
            r.Handler.Fallback = () => throw new HttpRequestException("no route");
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(1), null);
            Assert.False(res.Success); Assert.Equal(0, res.HttpStatus); Assert.Equal(1, res.Rejected);
        }

        [Theory]
        [InlineData(400)] [InlineData(401)] [InlineData(403)] [InlineData(404)] [InlineData(413)]
        public void Does_not_retry_client_errors(int code)
        {
            var r = new Rig();
            r.Handler.Fallback = () => Status((HttpStatusCode)code);
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(2), null);
            Assert.False(res.Success);
            Assert.Equal(1, res.Attempts);
            Assert.Empty(r.Delays);
            Assert.Equal(2, res.Rejected);
            Assert.Equal(code, res.HttpStatus);
        }

        [Fact]
        public void Redirect_is_not_followed_or_retried()
        {
            var r = new Rig();
            r.Handler.Fallback = () => Status(HttpStatusCode.Found);
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(1), null);
            Assert.False(res.Success); Assert.Equal(1, res.Attempts);
        }

        [Fact]
        public void Retry_After_is_honoured_and_capped()
        {
            var r = new Rig(o => o.MaxWait = TimeSpan.FromSeconds(10));
            r.Handler.Script.Enqueue(() => { var m = Status((HttpStatusCode)429); m.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7)); return m; });
            r.Handler.Script.Enqueue(() => { var m = Status((HttpStatusCode)429); m.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(600)); return m; });
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(1), null);
            Assert.True(res.Success);
            Assert.Equal(TimeSpan.FromSeconds(7), r.Delays[0]);
            Assert.Equal(TimeSpan.FromSeconds(10), r.Delays[1]);
        }

        [Fact]
        public void Overall_deadline_stops_remaining_work()
        {
            var r = new Rig(o => { o.Deadline = TimeSpan.FromSeconds(10); o.MaxWait = TimeSpan.FromSeconds(6); });
            r.Handler.Fallback = () => { var m = Status(HttpStatusCode.ServiceUnavailable); m.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(6)); return m; };
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(3), null);
            Assert.False(res.Success);
            Assert.Equal(3, res.Rejected);
            Assert.True(res.Attempts < 4);
            Assert.Contains("deadline", res.Message);
        }

        [Fact]
        public void Deadline_already_passed_sends_nothing_for_later_batches()
        {
            var r = new Rig(o => o.Deadline = TimeSpan.Zero);
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(2), null);
            Assert.False(res.Success);
            Assert.Empty(r.Handler.Requests);
            Assert.Equal(2, res.Rejected);
        }

        // ---------- validation ----------

        [Theory]
        [InlineData(null, Token)] [InlineData("", Token)] [InlineData("   ", Token)]
        [InlineData("not a url", Token)] [InlineData("ftp://x.example.com", Token)]
        [InlineData("http://abc.live.dynatrace.com/api/v2/otlp", Token)]
        [InlineData("https://user:pw@abc.live.dynatrace.com/api/v2/otlp", Token)]
        [InlineData(Endpoint, null)] [InlineData(Endpoint, "")] [InlineData(Endpoint, "  ")]
        [InlineData(Endpoint, "tok en")] [InlineData(Endpoint, "tok\nen")]
        public void Invalid_endpoint_or_token_returns_failure_without_request(string? endpoint, string? token)
        {
            var r = new Rig();
            var res = r.Sender.SendLogs(endpoint, token, Res, Logs(1), null);
            Assert.False(res.Success);
            Assert.Equal(0, res.Attempts);
            Assert.False(string.IsNullOrWhiteSpace(res.Message));
            Assert.Empty(r.Handler.Requests);
            Assert.DoesNotContain("tok", res.Message.Replace("token", "").Replace("Token", ""), StringComparison.Ordinal);
            Assert.False(r.Sender.TestConnection(endpoint, token).Success);
        }

        [Theory]
        [InlineData("http://localhost:4318/api/v2/otlp")]
        [InlineData("http://127.0.0.1:4318")]
        [InlineData("http://[::1]:4318")]
        public void Http_is_allowed_for_loopback(string endpoint)
        {
            var r = new Rig();
            Assert.True(r.Sender.SendLogs(endpoint, Token, Res, Logs(1), null).Success);
        }

        // ---------- token safety ----------

        [Fact]
        public void Token_never_appears_in_messages()
        {
            foreach (var code in new[] { 400, 401, 403, 404, 413, 429, 503 })
            {
                var r = new Rig();
                r.Handler.Fallback = () => Status((HttpStatusCode)code);
                Assert.DoesNotContain(Token, r.Sender.SendLogs(Endpoint, Token, Res, Logs(1), null).Message);
                Assert.DoesNotContain(Token, r.Sender.TestConnection(Endpoint, Token).Message);
            }
            var e = new Rig();
            e.Handler.Fallback = () => throw new HttpRequestException("leak " + Token);
            Assert.DoesNotContain(Token, e.Sender.SendLogs(Endpoint, Token, Res, Logs(1), null).Message);
            Assert.DoesNotContain(Token, e.Sender.TestConnection(Endpoint, Token).Message);
        }

        // ---------- empty / large ----------

        [Fact]
        public void Empty_input_sends_nothing()
        {
            var r = new Rig();
            var res = r.Sender.SendLogs(Endpoint, Token, Res, new List<LogEntry>(), null);
            Assert.True(res.Success); Assert.Equal(0, res.Attempts); Assert.Empty(r.Handler.Requests);
            Assert.True(r.Sender.SendSpans(Endpoint, Token, Res, null, null).Success);
            Assert.True(r.Sender.SendMetrics(Endpoint, Token, Res, null, null).Success);
            Assert.Empty(r.Handler.Requests);
        }

        [Fact]
        public void Large_input_is_split_into_several_requests()
        {
            var r = new Rig();
            var body = new string('x', 200_000);
            var res = r.Sender.SendLogs(Endpoint, Token, Res, Logs(60, body), null); // ~12 MB
            Assert.True(res.Success);
            Assert.Equal(60, res.Accepted);
            Assert.True(r.Handler.Requests.Count >= 3);
            Assert.All(r.Handler.Requests, q => Assert.True(q.Length < 5_500_000));
        }

        [Fact]
        public void Oversized_single_record_counts_as_skipped()
        {
            var r = new Rig();
            var logs = Logs(2); logs.Add(new LogEntry { Timestamp = T0, Severity = "INFO", Body = new string('y', 5_000_000) });
            var res = r.Sender.SendLogs(Endpoint, Token, Res, logs, null);
            Assert.False(res.Success);
            Assert.Equal(1, res.Skipped);
            Assert.Equal(2, res.Accepted);
        }

        // ---------- TestConnection ----------

        [Fact]
        public void TestConnection_all_ok_sends_empty_bodies_to_three_paths()
        {
            var r = new Rig();
            var res = r.Sender.TestConnection(Endpoint, Token);
            Assert.True(res.Success);
            Assert.Equal("logs: ok, traces: ok, metrics: ok", res.Message);
            Assert.Equal(3, r.Handler.Requests.Count);
            Assert.All(r.Handler.Requests, q => { Assert.Equal(0, q.Length); Assert.Equal("Bearer " + Token, q.Auth); });
            Assert.Equal(new[] { "/v1/logs", "/v1/traces", "/v1/metrics" }, r.Handler.Requests.Select(q => new Uri(q.Url).AbsolutePath.Replace("/api/v2/otlp", "")));
        }

        [Fact]
        public void TestConnection_reports_per_signal_status()
        {
            var r = new Rig();
            r.Handler.Script.Enqueue(() => Status(HttpStatusCode.OK));
            r.Handler.Script.Enqueue(() => Status(HttpStatusCode.Forbidden));
            r.Handler.Script.Enqueue(() => Status(HttpStatusCode.Unauthorized));
            var res = r.Sender.TestConnection(Endpoint, Token);
            Assert.False(res.Success);
            Assert.Contains("logs: ok", res.Message);
            Assert.Contains("traces: 403", res.Message);
            Assert.Contains("openpipeline:traces:ingest", res.Message);
            Assert.Contains("metrics: 401", res.Message);
        }

        [Fact]
        public void TestConnection_404_on_apps_host_hints_live_host()
        {
            var r = new Rig();
            r.Handler.Fallback = () => Status(HttpStatusCode.NotFound);
            var res = r.Sender.TestConnection("https://abc12345.apps.dynatrace.com/api/v2/otlp", Token);
            Assert.False(res.Success);
            Assert.Contains(".live.", res.Message);
        }

        // ---------- real HTTP over loopback ----------

        [Fact]
        public async Task Works_against_local_HttpListener_and_does_not_follow_redirects()
        {
            var port = FreePort();
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();
            var seen = new List<string>();
            var server = Task.Run(async () =>
            {
                for (var i = 0; i < 2; i++)
                {
                    var ctx = await listener.GetContextAsync();
                    seen.Add(ctx.Request.Url!.AbsolutePath + "|" + ctx.Request.Headers["Authorization"]);
                    if (ctx.Request.Url.AbsolutePath.EndsWith("/v1/traces"))
                    {
                        ctx.Response.StatusCode = 302; ctx.Response.RedirectLocation = "http://127.0.0.1:1/elsewhere";
                    }
                    else ctx.Response.StatusCode = 200;
                    ctx.Response.Close();
                }
            });
            var sender = new OtlpSender(new SenderOptions { Delay = _ => Task.CompletedTask });
            var ep = $"http://127.0.0.1:{port}/api/v2/otlp";
            var ok = await Task.Run(() => sender.SendLogs(ep, Token, Res, Logs(1), null));
            var redir = await Task.Run(() => sender.SendSpans(ep, Token, Res, Spans(1), null));
            await server;
            Assert.True(ok.Success);
            Assert.False(redir.Success);
            Assert.Equal(302, redir.HttpStatus);
            Assert.Equal(2, seen.Count);
            Assert.Equal("/api/v2/otlp/v1/logs|Bearer " + Token, seen[0]);
        }

        private static int FreePort()
        {
            var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p;
        }

        [Theory]
        [InlineData("https://abc12345.live.dynatrace.com/api/v2/otlp", true)]
        [InlineData("https://abc12345.sprint.dynatracelabs.com/api/v2/otlp", true)]
        [InlineData("http://127.0.0.1:4318", true)]
        [InlineData("https://attacker.example/api/v2/otlp", false)]
        [InlineData("https://abc12345.live.dynatrace.com.attacker.example/api/v2/otlp", false)]
        [InlineData("https://169.254.169.254/latest", false)]
        [InlineData("https://abc12345.live.dynatrace.com:8443/api/v2/otlp", false)]
        public void Token_is_only_sent_to_dynatrace_hosts(string endpoint, bool ok) =>
            Assert.Equal(ok, OtlpSender.TryValidate(endpoint, "dt0s16.AAAA.BBBB", out _, out _, out _));

        [Fact]
        public void Retry_policy_retries_429_and_5xx_but_not_408()
        {
            Assert.True(OtlpSender.IsRetryable(429));
            Assert.True(OtlpSender.IsRetryable(503));
            Assert.False(OtlpSender.IsRetryable(408));
            Assert.False(OtlpSender.IsRetryable(400));
        }
    }
}
