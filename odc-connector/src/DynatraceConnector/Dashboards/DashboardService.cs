using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using OutSystemsDynatrace.Connector.Http;

namespace OutSystemsDynatrace.Connector.Dashboards
{
    /// <summary>
    /// Catalog, preview and import of dashboards. Stateless; one HttpClient is injected so tests can use a fake handler.
    /// Safety rules: fixed host allowlist (https only), manual redirect handling, size caps, SHA-256 check before parsing,
    /// dashboard path taken only from the catalog entry, token never copied into messages.
    /// </summary>
    internal sealed class DashboardService
    {
        public const string Repository = "StefanPostma/Outsystems-Dynatrace-Log-Integration";
        public const string DocumentType = "dashboard";
        public const string DocumentIdPrefix = "odc-";
        public const int MaxCatalogBytes = 1_000_000;
        public const int MaxDashboardBytes = 2_000_000;
        public const int MaxApiBytes = 1_000_000;
        private const int MaxRedirects = 3;
        private static readonly string[] AllowedHosts = { "raw.githubusercontent.com", "api.github.com" };
        private static readonly Regex RefPattern = new(@"^[A-Za-z0-9._][A-Za-z0-9._/-]{0,99}$", RegexOptions.Compiled);
        private static readonly Regex Sha256Pattern = new(@"^[0-9a-fA-F]{64}$", RegexOptions.Compiled);
        private static readonly Regex IdPattern = new(@"^[A-Za-z0-9-]{1,90}$", RegexOptions.Compiled);

        private static readonly Lazy<HttpClient> DefaultClient = new(() =>
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
            { Timeout = TimeSpan.FromSeconds(15) });

        public static DashboardService Default() => new(DefaultClient.Value);

        private readonly HttpClient _http;
        private readonly string _repository;

        public DashboardService(HttpClient http, string repository = Repository)
        {
            _http = http;
            _repository = repository;
        }

        // ---------- results ----------

        internal sealed record Entry(string Id, string Name, string Track, string Platform, string Path, string Sha256, int Tiles);
        internal sealed record CatalogResult(bool Success, string ResolvedRef, string Message, List<Entry> Entries);
        internal sealed record PreviewResult(bool Success, string ResolvedRef, string Name, int Tiles, List<string> Queries, bool ChecksumOk, string Message);
        internal sealed record ImportOutcome(bool Success, string Action, string DocumentId, string ResolvedRef, bool ChecksumOk, string Message);

        // Fetched, checksum-verified dashboard (internal use).
        private sealed record Fetched(Entry Entry, string ResolvedRef, byte[] Bytes, string Note);
        private sealed class Fail : Exception { public bool Checksum; public Fail(string m, bool checksum = false) : base(m) { Checksum = checksum; } }

        // ---------- validation helpers ----------

        public static bool IsValidRef(string? gitRef) =>
            gitRef != null && RefPattern.IsMatch(gitRef) && !gitRef.Contains("..") && !gitRef.Contains("//") && !gitRef.EndsWith('/');

        internal static bool IsSafeRepoPath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path) || path.Length > 300 || path.StartsWith('/') || path.Contains('\\') || path.Contains(':')
                || path.Contains('?') || path.Contains('#') || path.Contains('%') || path.Any(char.IsControl)) return false;
            var parts = path.Split('/');
            return path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && parts.Contains("dashboards")
                && parts.All(s => s.Length > 0 && s != "." && s != ".." && !s.StartsWith('.'));
        }

        public static string DocumentIdFor(string catalogId) => DocumentIdPrefix + catalogId;

        /// <summary>Validates and normalises the platform URL. Returns null base and a message when invalid.</summary>
        internal static bool TryNormalizePlatformUrl(string? url, out Uri baseUri, out string error)
        {
            baseUri = null!;
            error = "";
            if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var u))
            { error = "platformUrl is missing or not a valid URL. Use https://<environment-id>.apps.dynatrace.com"; return false; }
            bool local = u.Host is "localhost" or "127.0.0.1" or "[::1]" or "::1";
            if (u.Scheme != Uri.UriSchemeHttps && !(local && u.Scheme == Uri.UriSchemeHttp))
            { error = "platformUrl must use https."; return false; }
            if (!local && !OtlpSender.IsDynatraceSaasHost(u.Host))
            { error = "platformUrl is not a Dynatrace SaaS host (*.dynatrace.com or *.dynatracelabs.com). The token is only sent to Dynatrace hosts."; return false; }
            if (!local && !u.IsDefaultPort)
            { error = "platformUrl must use the default https port."; return false; }
            if (u.Host.Contains(".live.", StringComparison.OrdinalIgnoreCase))
            { error = "platformUrl points at a classic '.live.' host. The Document API lives on the platform host: use https://<environment-id>.apps.dynatrace.com (replace '.live.dynatrace.com' with '.apps.dynatrace.com')."; return false; }
            if (!string.IsNullOrEmpty(u.UserInfo) || !string.IsNullOrEmpty(u.Query) || !string.IsNullOrEmpty(u.Fragment) || (u.AbsolutePath != "/" && u.AbsolutePath != ""))
            { error = "platformUrl must be only the origin, for example https://<environment-id>.apps.dynatrace.com (no path, query or credentials)."; return false; }
            baseUri = new Uri(u.GetLeftPart(UriPartial.Authority));
            return true;
        }

        private static string EncodePath(string path) => string.Join("/", path.Split('/').Select(Uri.EscapeDataString));

        private static string Scrub(string text, string? secret)
        {
            if (!string.IsNullOrEmpty(secret)) text = text.Replace(secret, "***");
            return text.Length > 300 ? text[..300] + "..." : text;
        }

        // ---------- HTTP ----------

        private static async Task<byte[]> ReadCappedAsync(HttpResponseMessage resp, int max, CancellationToken ct)
        {
            if (resp.Content.Headers.ContentLength is long len && len > max) throw new Fail($"Response larger than the {max / 1000} KB limit.");
            await using var s = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
            using var ms = new MemoryStream();
            var buf = new byte[16 * 1024];
            int n;
            while ((n = await s.ReadAsync(buf, ct).ConfigureAwait(false)) > 0)
            {
                if (ms.Length + n > max) throw new Fail($"Response larger than the {max / 1000} KB limit.");
                ms.Write(buf, 0, n);
            }
            return ms.ToArray();
        }

        /// <summary>GET from the GitHub allowlist. Follows at most 3 redirects, each re-checked against the allowlist.</summary>
        private async Task<(HttpStatusCode Status, byte[] Body)> GitHubGetAsync(Uri uri, int maxBytes, bool json, CancellationToken ct)
        {
            for (int hop = 0; hop <= MaxRedirects; hop++)
            {
                if (uri.Scheme != Uri.UriSchemeHttps || !AllowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase) || !uri.IsDefaultPort)
                    throw new Fail($"Blocked request to a host that is not allowed ({uri.Host}).");
                using var req = new HttpRequestMessage(HttpMethod.Get, uri);
                req.Headers.UserAgent.ParseAdd("OutSystems-Dynatrace-Connector");
                if (json) req.Headers.Accept.ParseAdd("application/vnd.github+json");
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if ((int)resp.StatusCode is >= 300 and < 400)
                {
                    var loc = resp.Headers.Location;
                    if (loc == null) throw new Fail("Redirect without a Location header.");
                    uri = loc.IsAbsoluteUri ? loc : new Uri(uri, loc);
                    continue;
                }
                if (!resp.IsSuccessStatusCode) return (resp.StatusCode, Array.Empty<byte>());
                return (resp.StatusCode, await ReadCappedAsync(resp, maxBytes, ct).ConfigureAwait(false));
            }
            throw new Fail("Too many redirects.");
        }

        // ---------- ref and catalog ----------

        private async Task<(string Ref, string Note)> ResolveRefAsync(string? gitRef, CancellationToken ct)
        {
            if (!string.IsNullOrWhiteSpace(gitRef) && !gitRef.Trim().Equals("latest", StringComparison.OrdinalIgnoreCase))
            {
                var r = gitRef.Trim();
                if (!IsValidRef(r)) throw new Fail("Invalid gitRef. Use latest, or a tag or branch name with letters, digits, '.', '_', '-' and '/' (max 100 characters).");
                return (r, "");
            }
            var (status, body) = await GitHubGetAsync(new Uri($"https://api.github.com/repos/{_repository}/releases/latest"), MaxApiBytes, true, ct).ConfigureAwait(false);
            if (status == HttpStatusCode.NotFound) throw new Fail("No release has been published yet. Pass gitRef \"main\" explicitly to use the unreleased branch.");
            if (status != HttpStatusCode.OK)
                throw new Fail(status is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests
                    ? "GitHub refused the release lookup (rate limit?). Try again later or pass an explicit tag."
                    : $"Could not look up the latest release (HTTP {(int)status}).");
            try
            {
                using var doc = JsonDocument.Parse(body);
                var tag = doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
                if (!IsValidRef(tag)) throw new Fail("The latest release has a tag name this connector will not use.");
                return (tag!, "");
            }
            catch (JsonException) { throw new Fail("Unexpected response from the GitHub release lookup."); }
        }

        private static byte[] StripBom(byte[] b) => b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? b[3..] : b;

        private Uri RawUri(string gitRef, string path) =>
            new($"https://raw.githubusercontent.com/{_repository}/{EncodePath(gitRef)}/{EncodePath(path)}");

        private async Task<(string Ref, string Note, List<Entry> Entries)> LoadCatalogAsync(string? gitRef, CancellationToken ct)
        {
            var (r, note) = await ResolveRefAsync(gitRef, ct).ConfigureAwait(false);
            var (status, body) = await GitHubGetAsync(RawUri(r, "dashboards/catalog.json"), MaxCatalogBytes, false, ct).ConfigureAwait(false);
            if (status == HttpStatusCode.NotFound) throw new Fail($"No dashboard catalog found at ref '{r}'.");
            if (status != HttpStatusCode.OK) throw new Fail($"Could not download the catalog (HTTP {(int)status}).");
            var entries = new List<Entry>();
            try
            {
                using var doc = JsonDocument.Parse(StripBom(body));
                if (!doc.RootElement.TryGetProperty("dashboards", out var arr) || arr.ValueKind != JsonValueKind.Array)
                    throw new Fail("The catalog has no 'dashboards' list.");
                foreach (var e in arr.EnumerateArray())
                {
                    string? S(string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                    var id = S("id"); var name = S("name"); var path = S("path"); var sha = S("sha256");
                    if (id == null || !IdPattern.IsMatch(id) || string.IsNullOrWhiteSpace(name) || !IsSafeRepoPath(path) || sha == null || !Sha256Pattern.IsMatch(sha)) continue;
                    int tiles = e.TryGetProperty("tiles", out var tv) && tv.ValueKind == JsonValueKind.Number && tv.TryGetInt32(out var ti) ? ti : 0;
                    entries.Add(new Entry(id, name!, S("track") ?? "", S("platform") ?? "", path!, sha.ToLowerInvariant(), tiles));
                }
            }
            catch (JsonException) { throw new Fail("The catalog is not valid JSON."); }
            return (r, note, entries);
        }

        public CatalogResult ListCatalog(string? gitRef) => Run(() =>
        {
            using var cts = Budget();
            try
            {
                var (r, note, entries) = LoadCatalogAsync(gitRef, cts.Token).GetAwaiter().GetResult();
                return new CatalogResult(true, r, $"{entries.Count} dashboards from '{r}'. {note}".Trim(), entries);
            }
            catch (Fail f) { return new CatalogResult(false, "", f.Message, new()); }
        }, ex => new CatalogResult(false, "", ex, new()));

        // ---------- fetch + verify ----------

        private async Task<Fetched> FetchVerifiedAsync(string? gitRef, string dashboardId, CancellationToken ct)
        {
            var (r, note, entries) = await LoadCatalogAsync(gitRef, ct).ConfigureAwait(false);
            var entry = entries.FirstOrDefault(e => e.Id == dashboardId);
            if (entry == null) throw new Fail($"Unknown dashboardId '{Scrub(dashboardId ?? "", null)}' in the catalog for ref '{r}'.");
            var (status, bytes) = await GitHubGetAsync(RawUri(r, entry.Path), MaxDashboardBytes, false, ct).ConfigureAwait(false);
            if (status != HttpStatusCode.OK) throw new Fail($"Could not download the dashboard file (HTTP {(int)status}).");
            var actual = Convert.ToHexString(SHA256.HashData(bytes));
            if (!actual.Equals(entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new Fail("Checksum mismatch: the dashboard file does not match the catalog. Nothing was imported. The file or the catalog may be outdated or tampered with.", true);
            return new Fetched(entry, r, bytes, note);
        }

        public PreviewResult Preview(string? gitRef, string dashboardId) => Run(() =>
        {
            using var cts = Budget();
            string resolved = "";
            try
            {
                var f = FetchVerifiedAsync(gitRef, dashboardId, cts.Token).GetAwaiter().GetResult();
                resolved = f.ResolvedRef;
                var (name, tiles, queries) = Inspect(f.Bytes, f.Entry.Name);
                return new PreviewResult(true, f.ResolvedRef, name, tiles, queries, true, $"Checksum verified. {f.Note}".Trim());
            }
            catch (Fail f) { return new PreviewResult(false, resolved, "", 0, new(), false, f.Message); }
        }, ex => new PreviewResult(false, "", "", 0, new(), false, ex));

        internal static (string Name, int Tiles, List<string> Queries) Inspect(byte[] bytes, string fallbackName)
        {
            try
            {
                using var doc = JsonDocument.Parse(StripBom(bytes));
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) throw new Fail("The dashboard file is not a JSON object.");
                var queries = new List<string>();
                if (root.TryGetProperty("variables", out var vars) && vars.ValueKind == JsonValueKind.Array)
                    foreach (var v in vars.EnumerateArray())
                        if (v.ValueKind == JsonValueKind.Object && v.TryGetProperty("type", out var ty) && ty.GetString() == "query"
                            && v.TryGetProperty("input", out var inp) && inp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(inp.GetString()))
                            queries.Add(inp.GetString()!);
                int tiles = 0;
                if (root.TryGetProperty("tiles", out var t))
                {
                    IEnumerable<JsonElement> items = t.ValueKind == JsonValueKind.Object ? t.EnumerateObject().Select(p => p.Value)
                        : t.ValueKind == JsonValueKind.Array ? t.EnumerateArray() : Enumerable.Empty<JsonElement>();
                    foreach (var tile in items)
                    {
                        tiles++;
                        if (tile.ValueKind == JsonValueKind.Object && tile.TryGetProperty("query", out var q) && q.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(q.GetString()))
                            queries.Add(q.GetString()!);
                    }
                }
                var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(n.GetString()) ? n.GetString()! : fallbackName;
                return (name, tiles, queries);
            }
            catch (JsonException) { throw new Fail("The dashboard file is not valid JSON."); }
        }

        // ---------- import ----------

        public ImportOutcome Import(string platformUrl, string token, string? gitRef, string dashboardId) => Run(() =>
        {
            using var cts = Budget();
            string resolved = "";
            try
            {
                if (string.IsNullOrWhiteSpace(token)) throw new Fail("A Dynatrace platform token is required.");
                if (!TryNormalizePlatformUrl(platformUrl, out var baseUri, out var urlError)) throw new Fail(urlError);
                var f = FetchVerifiedAsync(gitRef, dashboardId, cts.Token).GetAwaiter().GetResult();   // verifies SHA-256 before anything else
                resolved = f.ResolvedRef;
                var (name, _, _) = Inspect(f.Bytes, f.Entry.Name);   // must be a parseable dashboard before we send it
                return UpsertAsync(baseUri, token.Trim(), f, name, cts.Token).GetAwaiter().GetResult();
            }
            catch (Fail f) { return new ImportOutcome(false, "none", "", resolved, !f.Checksum, Scrub(f.Message, token?.Trim())); }
        }, ex => new ImportOutcome(false, "none", "", "", true, ex));

        internal static string BuildDescription(Entry e, string gitRef)
        {
            var d = $"Imported by the OutSystems Dynatrace connector. catalog={e.Id}; sha256={e.Sha256}; ref={gitRef}";
            return d.Length > 256 ? d[..256] : d;
        }

        private async Task<ImportOutcome> UpsertAsync(Uri baseUri, string token, Fetched f, string name, CancellationToken ct)
        {
            var docId = DocumentIdFor(f.Entry.Id);
            var docs = new Uri(baseUri, "/platform/document/v1/documents");
            var description = BuildDescription(f.Entry, f.ResolvedRef);
            if (name.Length > 128) name = name[..128];

            // 1. Does the document exist? (deterministic id derived from the catalog id)
            using (var get = Authed(HttpMethod.Get, new Uri(baseUri, $"/platform/document/v1/documents/{docId}/metadata"), token))
            {
                var (status, body) = await SendDtAsync(get, token, ct).ConfigureAwait(false);
                if (status == HttpStatusCode.OK)
                {
                    string? version, type;
                    try
                    {
                        using var j = JsonDocument.Parse(body);
                        var root = j.RootElement.TryGetProperty("documentMetadata", out var m) ? m : j.RootElement;
                        version = root.TryGetProperty("version", out var v) ? (v.ValueKind == JsonValueKind.Number ? v.GetRawText() : v.GetString()) : null;
                        type = root.TryGetProperty("type", out var ty) ? ty.GetString() : null;
                    }
                    catch (JsonException) { throw new Fail("Unexpected metadata response from Dynatrace."); }
                    if (string.IsNullOrEmpty(version)) throw new Fail("Dynatrace did not return a document version, so the update was not attempted.");
                    if (type != DocumentType) throw new Fail($"A document with id '{docId}' already exists but is not a dashboard. Nothing was changed.");
                    // 2a. update in place with optimistic locking
                    var patchUri = new Uri(baseUri, $"/platform/document/v1/documents/{docId}?optimistic-locking-version={Uri.EscapeDataString(version)}");
                    using var patch = Authed(HttpMethod.Patch, patchUri, token);
                    patch.Content = Multipart(new[] { ("name", name), ("description", description) }, f.Bytes);
                    var (ps, pb) = await SendDtAsync(patch, token, ct).ConfigureAwait(false);
                    if (ps == HttpStatusCode.OK) return new ImportOutcome(true, "updated", docId, f.ResolvedRef, true, $"Dashboard '{name}' updated from '{f.ResolvedRef}'. {f.Note}".Trim());
                    throw new Fail(DescribeFailure(ps, pb, token, update: true));
                }
                if (status != HttpStatusCode.NotFound) throw new Fail(DescribeFailure(status, body, token, update: false));
            }

            // 2b. create with the deterministic id
            using var post = Authed(HttpMethod.Post, docs, token);
            post.Content = Multipart(new[] { ("id", docId), ("name", name), ("type", DocumentType), ("description", description) }, f.Bytes);
            var (cs, cb) = await SendDtAsync(post, token, ct).ConfigureAwait(false);
            if (cs == HttpStatusCode.Created || cs == HttpStatusCode.OK)
                return new ImportOutcome(true, "created", docId, f.ResolvedRef, true, $"Dashboard '{name}' created from '{f.ResolvedRef}'. It is private to the token's owner; share it in Dynatrace. {f.Note}".Trim());
            throw new Fail(DescribeFailure(cs, cb, token, update: false));
        }

        private static HttpRequestMessage Authed(HttpMethod m, Uri uri, string token)
        {
            var r = new HttpRequestMessage(m, uri);
            r.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            r.Headers.Accept.ParseAdd("application/json");
            r.Headers.UserAgent.ParseAdd("OutSystems-Dynatrace-Connector");
            return r;
        }

        private static MultipartFormDataContent Multipart((string Name, string Value)[] fields, byte[] content)
        {
            var boundary = "----odcconnector" + Guid.NewGuid().ToString("N");
            var mp = new MultipartFormDataContent(boundary);
            mp.Headers.ContentType = MediaTypeHeaderValue.Parse($"multipart/form-data; boundary={boundary}");
            foreach (var (n, v) in fields)
            {
                var part = new ByteArrayContent(Encoding.UTF8.GetBytes(v));
                mp.Add(part, n);
            }
            var file = new ByteArrayContent(content);
            file.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            mp.Add(file, "content", "dashboard.json");
            return mp;
        }

        /// <summary>Dynatrace calls never follow redirects (the token must not leave the platform host).</summary>
        private async Task<(HttpStatusCode Status, string Body)> SendDtAsync(HttpRequestMessage req, string token, CancellationToken ct)
        {
            try
            {
                using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                if ((int)resp.StatusCode is >= 300 and < 400) throw new Fail($"Dynatrace answered with a redirect (HTTP {(int)resp.StatusCode}). Check platformUrl.");
                var bytes = await ReadCappedAsync(resp, MaxApiBytes, ct).ConfigureAwait(false);
                return (resp.StatusCode, Encoding.UTF8.GetString(bytes));
            }
            catch (HttpRequestException ex) { throw new Fail($"Could not reach Dynatrace: {Scrub(ex.Message, token)}"); }
            catch (TaskCanceledException) { throw new Fail("Dynatrace did not answer in time."); }
        }

        private static string DescribeFailure(HttpStatusCode status, string body, string token, bool update)
        {
            string detail = "";
            try
            {
                using var j = JsonDocument.Parse(body);
                if (j.RootElement.TryGetProperty("error", out var e) && e.TryGetProperty("message", out var m)) detail = " " + Scrub(m.GetString() ?? "", token);
            }
            catch (JsonException) { }
            string head = (int)status switch
            {
                401 => "Dynatrace rejected the token (HTTP 401). Check the token and that it was created in this environment.",
                403 => "Access denied (HTTP 403). The token needs the scopes document:documents:read and document:documents:write, and the user must be allowed to use documents.",
                404 => "Dynatrace returned 404. Check platformUrl (use the .apps.dynatrace.com host).",
                409 => update
                    ? "The dashboard was changed or locked by someone else while importing (HTTP 409, optimistic locking). Run the import again."
                    : "A document with this id already exists but is not accessible to this token, or is in the trash (HTTP 409). Restore or delete it in Dynatrace, then retry.",
                413 => "The dashboard is larger than Dynatrace allows (HTTP 413).",
                429 => "Dynatrace is rate limiting requests (HTTP 429). Try again shortly.",
                507 => "Dynatrace document storage quota or document count exceeded (HTTP 507).",
                >= 500 => $"Dynatrace had a temporary problem (HTTP {(int)status}). Try again.",
                _ => $"Dynatrace answered HTTP {(int)status}.",
            };
            return head + detail;
        }

        // ---------- plumbing ----------

        private static CancellationTokenSource Budget() => new(TimeSpan.FromSeconds(80));   // ODC limit is 95 s

        private static T Run<T>(Func<T> body, Func<string, T> onError)
        {
            try { return body(); }
            catch (OperationCanceledException) { return onError("The operation timed out."); }
            catch (Fail f) { return onError(f.Message); }
            catch (HttpRequestException) { return onError("Network error while contacting the server."); }
            catch (Exception) { return onError("Unexpected error."); }
        }
    }
}
