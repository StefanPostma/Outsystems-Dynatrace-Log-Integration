using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using OpenTelemetry.Proto.Collector.Logs.V1;
using OpenTelemetry.Proto.Collector.Metrics.V1;
using OpenTelemetry.Proto.Collector.Trace.V1;
using OutSystemsDynatrace.Connector.Otlp;

namespace OutSystemsDynatrace.Connector.Http
{
    internal enum Signal { Logs, Traces, Metrics }

    /// <summary>Tunables, injectable so tests do not sleep.</summary>
    internal sealed class SenderOptions
    {
        public int MaxAttemptsPerBatch { get; set; } = 4;
        public TimeSpan Deadline { get; set; } = TimeSpan.FromSeconds(80);
        public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(30);
        public TimeSpan BaseBackoff { get; set; } = TimeSpan.FromMilliseconds(500);
        public TimeSpan MaxWait { get; set; } = TimeSpan.FromSeconds(15);
        /// <summary>Waits between retries. Default really sleeps.</summary>
        public Func<TimeSpan, Task> Delay { get; set; } = d => Task.Delay(d);
        /// <summary>Elapsed time since the action started. Default is a real stopwatch.</summary>
        public Func<Stopwatch, TimeSpan>? Clock { get; set; }
        public Func<double> Random { get; set; } = () => System.Random.Shared.NextDouble();
    }

    /// <summary>POSTs OTLP/protobuf batches with retry, partial-success handling and a hard deadline. Holds no state between calls.</summary>
    internal sealed class OtlpSender
    {
        private static readonly Lazy<HttpClient> SharedClient = new(() =>
        {
            var handler = new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, ConnectTimeout = TimeSpan.FromSeconds(10) };
            return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        });

        public static OtlpSender Default { get; } = new(new SenderOptions());

        private readonly Lazy<HttpClient> _client;
        private readonly SenderOptions _options;

        public OtlpSender(SenderOptions options, HttpClient? client = null)
        {
            _options = options;
            _client = client != null ? new Lazy<HttpClient>(client) : SharedClient;
        }

        public SendResult SendLogs(string? endpoint, string? token, ResourceInfo resource, IEnumerable<LogEntry>? logs, bool? redact) =>
            Run(endpoint, token, Signal.Logs, () => LogEncoder.Encode(resource, logs, Redact(redact)));

        public SendResult SendSpans(string? endpoint, string? token, ResourceInfo resource, IEnumerable<SpanEntry>? spans, bool? redact) =>
            Run(endpoint, token, Signal.Traces, () => SpanEncoder.Encode(resource, spans, Redact(redact)));

        public SendResult SendMetrics(string? endpoint, string? token, ResourceInfo resource, IEnumerable<MetricPoint>? points, bool? redact) =>
            Run(endpoint, token, Signal.Metrics, () => MetricEncoder.Encode(resource, points, Redact(redact)));

        private static Redactor Redact(bool? redact) => redact ?? true ? Redactor.Default : Redactor.None;

        private static string Path(Signal s) => s switch { Signal.Logs => "/v1/logs", Signal.Traces => "/v1/traces", _ => "/v1/metrics" };
        private static string Noun(Signal s) => s switch { Signal.Logs => "logs", Signal.Traces => "spans", _ => "metric points" };
        private static string Scope(Signal s) => s switch { Signal.Logs => "openpipeline:logs:ingest", Signal.Traces => "openpipeline:traces:ingest", _ => "openpipeline:metrics:ingest" };

        // ---------- validation ----------

        internal static bool TryValidate(string? endpoint, string? token, out string baseUrl, out string cleanToken, out string error)
        {
            baseUrl = string.Empty; cleanToken = string.Empty; error = string.Empty;
            if (string.IsNullOrWhiteSpace(endpoint)) { error = "Endpoint is empty. Use https://<environment-id>.live.dynatrace.com/api/v2/otlp."; return false; }
            if (string.IsNullOrWhiteSpace(token)) { error = "Token is empty. Create a platform token with the openpipeline:logs:ingest, openpipeline:traces:ingest and openpipeline:metrics:ingest scopes."; return false; }
            var t = token.Trim();
            if (t.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) { error = "Token is malformed (contains whitespace or control characters)."; return false; }
            if (!Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)) { error = "Endpoint is not a valid absolute URL."; return false; }
            if (!string.IsNullOrEmpty(uri.UserInfo)) { error = "Endpoint must not contain credentials."; return false; }
            if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) { error = "Endpoint must not contain a query string or fragment."; return false; }
            var loopback = uri.IsLoopback;
            if (uri.Scheme == Uri.UriSchemeHttp && !loopback) { error = "Endpoint must use https (http is only accepted for localhost)."; return false; }
            if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) { error = "Endpoint must use https."; return false; }
            if (!loopback && !IsDynatraceSaasHost(uri.Host)) { error = "Endpoint host is not a Dynatrace SaaS host (*.dynatrace.com or *.dynatracelabs.com). The token is only sent to Dynatrace hosts."; return false; }
            if (!loopback && !uri.IsDefaultPort) { error = "Endpoint must use the default https port."; return false; }
            baseUrl = uri.GetLeftPart(UriPartial.Path).TrimEnd('/');
            cleanToken = t;
            return true;
        }

        /// <summary>The token is only ever sent to Dynatrace SaaS hosts, so a mistyped or hostile URL cannot collect it.</summary>
        internal static bool IsDynatraceSaasHost(string host) =>
            host.EndsWith(".dynatrace.com", StringComparison.OrdinalIgnoreCase) || host.EndsWith(".dynatracelabs.com", StringComparison.OrdinalIgnoreCase);

        // ---------- send ----------

        private SendResult Run(string? endpoint, string? token, Signal signal, Func<EncodeResult> encode)
        {
            try
            {
                if (!TryValidate(endpoint, token, out var baseUrl, out var tok, out var error))
                    return new SendResult { Success = false, Message = error };

                var encoded = encode();
                var result = new SendResult();
                if (encoded.Batches.Count == 0)
                {
                    result.Skipped = encoded.Skipped;
                    result.Success = encoded.Skipped == 0;
                    result.Message = encoded.Skipped == 0 ? "Nothing to send." : $"Nothing sent: {encoded.Skipped} {Noun(signal)} skipped (invalid or too large).";
                    return result;
                }
                return Post(baseUrl, tok, signal, encoded);
            }
            catch (Exception ex)
            {
                return new SendResult { Success = false, Message = Scrub($"Unexpected error: {ex.GetType().Name}", token) };
            }
        }

        private SendResult Post(string baseUrl, string token, Signal signal, EncodeResult encoded)
        {
            var sw = Stopwatch.StartNew();
            TimeSpan Elapsed() => _options.Clock?.Invoke(sw) ?? sw.Elapsed;
            var url = baseUrl + Path(signal);
            var res = new SendResult { Skipped = encoded.Skipped };
            string? firstFailure = null;
            var deadlineHit = false;
            var requests = 0;

            foreach (var batch in encoded.Batches)
            {
                if (deadlineHit || Elapsed() >= _options.Deadline)
                {
                    deadlineHit = true;
                    res.Rejected += batch.Count;
                    continue;
                }
                var (ok, status, rejected, failure) = SendBatch(url, token, signal, batch, Elapsed, ref requests, out var hitDeadline);
                if (status != 0) res.HttpStatus = status;
                if (hitDeadline) deadlineHit = true;
                if (ok) { res.Rejected += rejected; res.Accepted += batch.Count - rejected; if (rejected > 0) firstFailure ??= $"{rejected} {Noun(signal)} rejected by Dynatrace"; }
                else { res.Rejected += batch.Count; firstFailure ??= failure; }
            }

            res.Attempts = requests;
            res.Success = res.Rejected == 0 && res.Skipped == 0;
            var parts = new List<string> { $"{res.Accepted} {Noun(signal)} accepted" };
            if (res.Rejected > 0) parts.Add($"{res.Rejected} rejected");
            if (res.Skipped > 0) parts.Add($"{res.Skipped} skipped (invalid or too large)");
            var msg = string.Join(", ", parts) + $" in {requests} request(s).";
            if (deadlineHit) msg += $" Stopped after {_options.Deadline.TotalSeconds:0}s overall deadline; remaining batches were not sent.";
            if (firstFailure != null) msg += " " + firstFailure + ".";
            res.Message = Scrub(msg, token);
            return res;
        }

        private (bool Ok, int Status, int Rejected, string? Failure) SendBatch(string url, string token, Signal signal, EncodedBatch batch,
            Func<TimeSpan> elapsed, ref int requests, out bool deadlineHit)
        {
            deadlineHit = false;
            var status = 0;
            string failure = "no attempt made";
            for (var attempt = 1; attempt <= _options.MaxAttemptsPerBatch; attempt++)
            {
                var remaining = _options.Deadline - elapsed();
                if (remaining <= TimeSpan.Zero) { deadlineHit = true; return (false, status, 0, $"deadline reached ({failure})"); }

                requests++;
                TimeSpan? retryAfter = null;
                bool retryable;
                try
                {
                    using var cts = new CancellationTokenSource(remaining < _options.RequestTimeout ? remaining : _options.RequestTimeout);
                    using var req = new HttpRequestMessage(HttpMethod.Post, url) { Content = new ByteArrayContent(batch.Payload) };
                    req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-protobuf");
                    req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                    using var resp = _client.Value.SendAsync(req, HttpCompletionOption.ResponseContentRead, cts.Token).GetAwaiter().GetResult();
                    status = (int)resp.StatusCode;
                    if (resp.IsSuccessStatusCode)
                    {
                        var body = resp.Content.ReadAsByteArrayAsync(cts.Token).GetAwaiter().GetResult();
                        return (true, status, ParseRejected(signal, body), null);
                    }
                    retryAfter = resp.Headers.RetryAfter?.Delta;
                    retryable = IsRetryable(status);
                    failure = Describe(status, signal, url);
                }
                catch (Exception ex) when (ex is TaskCanceledException or OperationCanceledException)
                {
                    // The request may already have been ingested: do not retry, so the batch is not stored twice.
                    retryable = false;
                    failure = "request timed out (not retried, the data may have been received)";
                }
                catch (Exception ex) when (ex is HttpRequestException or IOException)
                {
                    retryable = true;
                    failure = "network error";
                }
                catch (Exception ex)
                {
                    retryable = false;
                    failure = $"unexpected error: {ex.GetType().Name}";
                }

                if (!retryable) return (false, status, 0, failure);
                if (attempt == _options.MaxAttemptsPerBatch) return (false, status, 0, $"{failure} (gave up after {attempt} attempts)");

                var wait = Backoff(attempt, retryAfter);
                if (elapsed() + wait >= _options.Deadline) { deadlineHit = true; return (false, status, 0, $"{failure} (deadline would be exceeded by retry)"); }
                _options.Delay(wait).GetAwaiter().GetResult();
            }
            return (false, status, 0, failure);
        }

        private TimeSpan Backoff(int attempt, TimeSpan? retryAfter)
        {
            var exp = TimeSpan.FromTicks(_options.BaseBackoff.Ticks << (attempt - 1));
            var jittered = TimeSpan.FromTicks((long)(exp.Ticks * (0.5 + 0.5 * _options.Random())));
            var wait = retryAfter is { } ra && ra > jittered ? ra : jittered;
            if (wait < TimeSpan.Zero) wait = TimeSpan.Zero;
            return wait > _options.MaxWait ? _options.MaxWait : wait;
        }

        internal static bool IsRetryable(int status) => status == 429 || status >= 500;

        private static int ParseRejected(Signal signal, byte[] body)
        {
            if (body.Length == 0) return 0;
            try
            {
                long n = signal switch
                {
                    Signal.Logs => ExportLogsServiceResponse.Parser.ParseFrom(body).PartialSuccess?.RejectedLogRecords ?? 0,
                    Signal.Traces => ExportTraceServiceResponse.Parser.ParseFrom(body).PartialSuccess?.RejectedSpans ?? 0,
                    _ => ExportMetricsServiceResponse.Parser.ParseFrom(body).PartialSuccess?.RejectedDataPoints ?? 0,
                };
                return (int)Math.Clamp(n, 0, int.MaxValue);
            }
            catch (Google.Protobuf.InvalidProtocolBufferException) { return 0; }
        }

        private static string Describe(int status, Signal signal, string url)
        {
            var apps = Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.Contains(".apps.", StringComparison.OrdinalIgnoreCase);
            return status switch
            {
                400 => "400 bad request (Dynatrace could not parse the payload)",
                401 => "401 unauthorized (token is invalid, expired or revoked)",
                403 => $"403 forbidden (token lacks the {Scope(signal)} scope)",
                404 => apps ? "404 not found (use the .live. host, e.g. https://<environment-id>.live.dynatrace.com/api/v2/otlp, not the .apps. host)"
                            : "404 not found (check the endpoint: https://<environment-id>.live.dynatrace.com/api/v2/otlp)",
                413 => "413 payload too large",
                429 => "429 rate limited",
                >= 300 and < 400 => $"{status} redirect not followed (check the endpoint URL)",
                _ => $"HTTP {status}",
            };
        }

        // ---------- connection test ----------

        public SendResult TestConnection(string? endpoint, string? token)
        {
            try
            {
                if (!TryValidate(endpoint, token, out var baseUrl, out var tok, out var error))
                    return new SendResult { Success = false, Message = error };

                var parts = new List<string>();
                var all = true; var lastStatus = 0; var attempts = 0;
                var sw = Stopwatch.StartNew();
                TimeSpan Elapsed() => _options.Clock?.Invoke(sw) ?? sw.Elapsed;
                foreach (var signal in new[] { Signal.Logs, Signal.Traces, Signal.Metrics })
                {
                    var name = signal.ToString().ToLowerInvariant();
                    var (ok, status, text) = ProbeOne(baseUrl + Path(signal), tok, signal, Elapsed, ref attempts);
                    if (status != 0) lastStatus = status;
                    all &= ok;
                    parts.Add($"{name}: {text}");
                }
                return new SendResult { Success = all, HttpStatus = lastStatus, Attempts = attempts, Message = Scrub(string.Join(", ", parts), token) };
            }
            catch (Exception ex)
            {
                return new SendResult { Success = false, Message = Scrub($"Unexpected error: {ex.GetType().Name}", token) };
            }
        }

        private (bool Ok, int Status, string Text) ProbeOne(string url, string token, Signal signal, Func<TimeSpan> elapsed, ref int attempts)
        {
            var empty = new EncodedBatch(Array.Empty<byte>(), 0);
            var requests = 0;
            var (ok, status, _, failure) = SendBatch(url, token, signal, empty, elapsed, ref requests, out _);
            attempts += requests;
            return ok ? (true, status, "ok") : (false, status, failure ?? "failed");
        }

        private static string Scrub(string text, string? token)
        {
            if (string.IsNullOrEmpty(token)) return text;
            var t = token.Trim();
            return t.Length == 0 ? text : text.Replace(t, "[token]", StringComparison.Ordinal);
        }
    }
}
