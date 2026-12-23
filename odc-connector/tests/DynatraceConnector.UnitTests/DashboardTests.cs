using System.Net;
using System.Security.Cryptography;
using System.Text;
using OutSystemsDynatrace.Connector.Dashboards;
using Xunit;

namespace OutSystemsDynatrace.Connector.UnitTests
{
    internal sealed class FakeHandler : HttpMessageHandler
    {
        public sealed record Seen(HttpMethod Method, Uri Uri, string? Auth, string Body, string? ContentType);
        public List<Seen> Requests { get; } = new();
        public Func<HttpRequestMessage, string, HttpResponseMessage> Responder { get; set; } = (_, _) => new HttpResponseMessage(HttpStatusCode.NotFound);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Seen(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(), body, request.Content?.Headers.ContentType?.ToString()));
            return Responder(request, body);
        }

        public static HttpResponseMessage Json(HttpStatusCode s, string json) =>
            new(s) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
    }

    public class DashboardTests
    {
        private const string Repo = DashboardService.Repository;
        private const string Token = "dt0s16.SECRETSECRET.TOPSECRETVALUE";
        private const string Platform = "https://abc12345.apps.dynatrace.com";
        private const string DashJson = "{\"version\":19,\"variables\":[{\"key\":\"App\",\"type\":\"query\",\"input\":\"fetch logs | summarize collectDistinct(app)\"},{\"key\":\"Env\",\"type\":\"csv\",\"input\":\"a,b\"}],\"tiles\":{\"1\":{\"type\":\"data\",\"query\":\"fetch logs | limit 1\"},\"2\":{\"type\":\"markdown\",\"content\":\"hi\"},\"3\":{\"type\":\"data\",\"query\":\"fetch spans\"}}}";
        private const string DashPath = "log-streaming/dashboards/1.0 Top findings.json";

        private static string Sha(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

        private static string Catalog(string sha) =>
            "{\"schemaVersion\":1,\"dashboards\":[{\"id\":\"log-streaming-1-0-top-findings\",\"name\":\"1.0 Top findings\",\"track\":\"log-streaming\",\"platform\":\"outsystems11\"," +
            "\"path\":\"" + DashPath + "\",\"sha256\":\"" + sha + "\",\"tiles\":3}," +
            "{\"id\":\"evil\",\"name\":\"x\",\"path\":\"../etc/passwd\",\"sha256\":\"" + sha + "\"}]}";

        /// <summary>Handler serving a release (or none), catalog, dashboard and a scriptable Dynatrace.</summary>
        private static FakeHandler Server(string? tag = "v1.2.0", string dash = DashJson, string? catalogSha = null,
            Func<HttpRequestMessage, string, HttpResponseMessage?>? dt = null)
        {
            var h = new FakeHandler();
            h.Responder = (req, body) =>
            {
                var u = req.RequestUri!;
                if (u.Host == "api.github.com")
                    return tag == null ? FakeHandler.Json(HttpStatusCode.NotFound, "{}") : FakeHandler.Json(HttpStatusCode.OK, "{\"tag_name\":\"" + tag + "\"}");
                if (u.Host == "raw.githubusercontent.com")
                {
                    if (u.AbsolutePath.EndsWith("/dashboards/catalog.json")) return FakeHandler.Json(HttpStatusCode.OK, Catalog(catalogSha ?? Sha(dash)));
                    if (u.AbsolutePath.EndsWith("Top%20findings.json")) return FakeHandler.Json(HttpStatusCode.OK, dash);
                    return new HttpResponseMessage(HttpStatusCode.NotFound);
                }
                return dt?.Invoke(req, body) ?? new HttpResponseMessage(HttpStatusCode.NotFound);
            };
            return h;
        }

        private static DashboardService Svc(FakeHandler h) => new(new HttpClient(h));

        // ---------- ref validation ----------

        [Theory]
        [InlineData("v1.0.0", true)]
        [InlineData("main", true)]
        [InlineData("release/2026-12", true)]
        [InlineData("a_b-c.d", true)]
        [InlineData("", false)]
        [InlineData("-x", false)]
        [InlineData("/x", false)]
        [InlineData("a..b", false)]
        [InlineData("a b", false)]
        [InlineData("a?b", false)]
        [InlineData("a%2e", false)]
        public void Ref_validation(string r, bool ok) => Assert.Equal(ok, DashboardService.IsValidRef(r));

        [Fact]
        public void Ref_validation_rejects_101_chars() => Assert.False(DashboardService.IsValidRef(new string('a', 101)));

        [Fact]
        public void Invalid_ref_makes_no_request()
        {
            var h = Server();
            var r = Svc(h).ListCatalog("../../x");
            Assert.False(r.Success);
            Assert.Empty(h.Requests);
        }

        // ---------- latest resolution ----------

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("latest")]
        [InlineData("LATEST")]
        public void Latest_uses_release_tag(string? input)
        {
            var h = Server(tag: "v1.2.0");
            var r = Svc(h).ListCatalog(input);
            Assert.True(r.Success);
            Assert.Equal("v1.2.0", r.ResolvedRef);
            Assert.Contains(h.Requests, x => x.Uri.AbsolutePath == $"/repos/{Repo}/releases/latest");
            Assert.Contains(h.Requests, x => x.Uri.AbsoluteUri == $"https://raw.githubusercontent.com/{Repo}/v1.2.0/dashboards/catalog.json");
            Assert.Single(r.Entries); // the entry with a traversal path is dropped
        }

        [Fact]
        public void Latest_without_release_fails_and_asks_for_explicit_main()
        {
            var r = Svc(Server(tag: null)).ListCatalog(null);
            Assert.False(r.Success);
            Assert.Contains("No release", r.Message);
            Assert.Contains("main", r.Message);
        }

        [Fact]
        public void Explicit_main_still_works_without_a_release()
        {
            var r = Svc(Server(tag: null)).ListCatalog("main");
            Assert.True(r.Success);
            Assert.Equal("main", r.ResolvedRef);
        }

        [Theory]
        [InlineData("log-streaming/dashboards/x.json", true)]
        [InlineData("dashboards/catalog.json", true)]
        [InlineData("odc-connector/src/Evil.cs", false)]
        [InlineData("log-streaming/dashboards/x.txt", false)]
        [InlineData("../dashboards/x.json", false)]
        public void Only_dashboard_json_paths_are_allowed(string path, bool ok) =>
            Assert.Equal(ok, DashboardService.IsSafeRepoPath(path));

        [Theory]
        [InlineData("https://abc12345.apps.dynatrace.com", true)]
        [InlineData("https://abc12345.sprint.apps.dynatracelabs.com", true)]
        [InlineData("https://attacker.example", false)]
        [InlineData("https://abc12345.apps.dynatrace.com.attacker.example", false)]
        [InlineData("https://169.254.169.254", false)]
        [InlineData("https://abc12345.apps.dynatrace.com:8443", false)]
        public void Platform_url_must_be_a_dynatrace_host(string url, bool ok) =>
            Assert.Equal(ok, DashboardService.TryNormalizePlatformUrl(url, out _, out _));

        [Fact]
        public void Explicit_ref_skips_release_lookup()
        {
            var h = Server();
            var r = Svc(h).ListCatalog("my-branch");
            Assert.Equal("my-branch", r.ResolvedRef);
            Assert.DoesNotContain(h.Requests, x => x.Uri.Host == "api.github.com");
        }

        [Fact]
        public void Release_with_hostile_tag_is_rejected()
        {
            var r = Svc(Server(tag: "../x")).ListCatalog(null);
            Assert.False(r.Success);
        }

        // ---------- allowlist, redirects, size ----------

        [Fact]
        public void Redirect_to_other_host_is_blocked()
        {
            var h = new FakeHandler();
            h.Responder = (req, _) =>
            {
                var resp = new HttpResponseMessage(HttpStatusCode.Found);
                resp.Headers.Location = new Uri("https://evil.example.com/dashboards/catalog.json");
                return resp;
            };
            var r = Svc(h).ListCatalog("main");
            Assert.False(r.Success);
            Assert.Contains("not allowed", r.Message);
            Assert.Single(h.Requests); // never requested the evil host
        }

        [Fact]
        public void Redirect_to_http_is_blocked()
        {
            var h = new FakeHandler();
            h.Responder = (req, _) =>
            {
                var resp = new HttpResponseMessage(HttpStatusCode.Found);
                resp.Headers.Location = new Uri("http://raw.githubusercontent.com/x");
                return resp;
            };
            Assert.False(Svc(h).ListCatalog("main").Success);
            Assert.Single(h.Requests);
        }

        [Fact]
        public void Redirect_within_allowlist_is_followed()
        {
            int n = 0;
            var h = new FakeHandler();
            h.Responder = (req, _) =>
            {
                if (n++ == 0)
                {
                    var resp = new HttpResponseMessage(HttpStatusCode.MovedPermanently);
                    resp.Headers.Location = new Uri("https://raw.githubusercontent.com/other/catalog.json");
                    return resp;
                }
                return FakeHandler.Json(HttpStatusCode.OK, Catalog(Sha(DashJson)));
            };
            Assert.True(Svc(h).ListCatalog("main").Success);
        }

        [Fact]
        public void Catalog_over_1MB_is_rejected()
        {
            var h = new FakeHandler { Responder = (_, _) => FakeHandler.Json(HttpStatusCode.OK, "{\"dashboards\":[],\"pad\":\"" + new string('a', 1_100_000) + "\"}") };
            var r = Svc(h).ListCatalog("main");
            Assert.False(r.Success);
            Assert.Contains("limit", r.Message);
        }

        [Fact]
        public void Dashboard_over_2MB_is_rejected()
        {
            var big = "{\"tiles\":{},\"pad\":\"" + new string('a', 2_100_000) + "\"}";
            var h = Server(dash: big, catalogSha: Sha(big));
            var r = Svc(h).Preview("main", "log-streaming-1-0-top-findings");
            Assert.False(r.Success);
            Assert.Contains("limit", r.Message);
        }

        [Fact]
        public void Dashboard_request_encodes_spaces_and_uses_catalog_path()
        {
            var h = Server();
            Svc(h).Preview("v1", "log-streaming-1-0-top-findings");
            Assert.Contains(h.Requests, x => x.Uri.AbsoluteUri == $"https://raw.githubusercontent.com/{Repo}/v1/log-streaming/dashboards/1.0%20Top%20findings.json");
        }

        [Fact]
        public void Unknown_dashboard_id_fails_and_traversal_entry_is_not_fetchable()
        {
            var h = Server();
            Assert.False(Svc(h).Preview("main", "nope").Success);
            Assert.False(Svc(h).Preview("main", "evil").Success);
            Assert.DoesNotContain(h.Requests, x => x.Uri.AbsolutePath.Contains("passwd"));
            Assert.False(Svc(h).Import(Platform, Token, "main", "../../x").Success);
        }

        // ---------- checksum ----------

        [Fact]
        public void Checksum_match_allows_preview_with_all_queries()
        {
            var r = Svc(Server()).Preview(null, "log-streaming-1-0-top-findings");
            Assert.True(r.Success);
            Assert.True(r.ChecksumOk);
            Assert.Equal("v1.2.0", r.ResolvedRef);
            Assert.Equal(3, r.Tiles);
            Assert.Equal("1.0 Top findings", r.Name);
            Assert.Equal(3, r.Queries.Count);
            Assert.Contains("fetch logs | summarize collectDistinct(app)", r.Queries);   // query variable
            Assert.Contains("fetch logs | limit 1", r.Queries);
            Assert.Contains("fetch spans", r.Queries);
            Assert.DoesNotContain("a,b", r.Queries);                                       // csv variable is not DQL
        }

        [Fact]
        public void Checksum_is_case_insensitive()
        {
            var h = Server(catalogSha: Sha(DashJson).ToUpperInvariant());
            Assert.True(Svc(h).Preview("main", "log-streaming-1-0-top-findings").ChecksumOk);
        }

        [Fact]
        public void Checksum_mismatch_fails_and_imports_nothing()
        {
            var h = Server(catalogSha: new string('0', 64), dt: (_, _) => new HttpResponseMessage(HttpStatusCode.Created));
            var p = Svc(h).Preview("main", "log-streaming-1-0-top-findings");
            Assert.False(p.Success);
            Assert.False(p.ChecksumOk);
            Assert.Empty(p.Queries);
            var i = Svc(h).Import(Platform, Token, "main", "log-streaming-1-0-top-findings");
            Assert.False(i.Success);
            Assert.Equal("none", i.Action);
            Assert.Contains("Checksum", i.Message);
            Assert.DoesNotContain(h.Requests, x => x.Uri.Host.EndsWith("dynatrace.com"));
        }

        [Fact]
        public void Invalid_json_with_matching_checksum_fails_cleanly()
        {
            var bad = "not json";
            var r = Svc(Server(dash: bad)).Preview("main", "log-streaming-1-0-top-findings");
            Assert.False(r.Success);
        }

        // ---------- import: create ----------

        private const string DocUrlBase = Platform + "/platform/document/v1/documents";

        [Fact]
        public void Import_creates_when_document_is_missing()
        {
            var h = Server(dt: (req, _) => req.Method == HttpMethod.Get
                ? FakeHandler.Json(HttpStatusCode.NotFound, "{\"error\":{\"code\":404,\"message\":\"not found\"}}")
                : FakeHandler.Json(HttpStatusCode.Created, "{\"id\":\"odc-log-streaming-1-0-top-findings\",\"version\":\"1\"}"));
            var r = Svc(h).Import(Platform, Token, null, "log-streaming-1-0-top-findings");
            Assert.True(r.Success);
            Assert.Equal("created", r.Action);
            Assert.Equal("odc-log-streaming-1-0-top-findings", r.DocumentId);
            Assert.Equal("v1.2.0", r.ResolvedRef);

            var get = h.Requests.First(x => x.Uri.Host.EndsWith("dynatrace.com"));
            Assert.Equal(HttpMethod.Get, get.Method);
            Assert.Equal(DocUrlBase + "/odc-log-streaming-1-0-top-findings/metadata", get.Uri.AbsoluteUri);
            var post = h.Requests.Last();
            Assert.Equal(HttpMethod.Post, post.Method);
            Assert.Equal(DocUrlBase, post.Uri.AbsoluteUri);
            Assert.Equal("Bearer " + Token, post.Auth);
            Assert.StartsWith("multipart/form-data", post.ContentType);
            Assert.Contains("name=id", post.Body); Assert.Contains("odc-log-streaming-1-0-top-findings", post.Body);
            Assert.Contains("name=type", post.Body); Assert.Contains("dashboard", post.Body);
            Assert.Contains("name=name", post.Body); Assert.Contains("1.0 Top findings", post.Body);
            Assert.Contains("name=description", post.Body); Assert.Contains("sha256=" + Sha(DashJson), post.Body);
            Assert.Contains("name=content", post.Body); Assert.Contains("filename=dashboard.json", post.Body);
            Assert.Contains("Content-Type: application/json", post.Body);
            Assert.Contains(DashJson, post.Body);   // the verified bytes are sent unchanged
        }

        // ---------- import: update ----------

        [Fact]
        public void Import_updates_in_place_with_optimistic_locking_version()
        {
            var h = Server(dt: (req, _) => req.Method == HttpMethod.Get
                ? FakeHandler.Json(HttpStatusCode.OK, "{\"id\":\"odc-log-streaming-1-0-top-findings\",\"type\":\"dashboard\",\"version\":\"7\"}")
                : FakeHandler.Json(HttpStatusCode.OK, "{\"documentMetadata\":{\"id\":\"odc-log-streaming-1-0-top-findings\",\"version\":\"8\"}}"));
            var r = Svc(h).Import(Platform, Token, "v1.0.0", "log-streaming-1-0-top-findings");
            Assert.True(r.Success);
            Assert.Equal("updated", r.Action);
            var patch = h.Requests.Last();
            Assert.Equal(HttpMethod.Patch, patch.Method);
            Assert.Equal(DocUrlBase + "/odc-log-streaming-1-0-top-findings?optimistic-locking-version=7", patch.Uri.AbsoluteUri);
            Assert.DoesNotContain("name=id", patch.Body);
            Assert.DoesNotContain("name=type", patch.Body);
            Assert.Contains(DashJson, patch.Body);
            Assert.Contains("ref=v1.0.0", patch.Body);
        }

        [Fact]
        public void Import_refuses_to_overwrite_a_non_dashboard()
        {
            var h = Server(dt: (req, _) => FakeHandler.Json(HttpStatusCode.OK, "{\"type\":\"notebook\",\"version\":\"1\"}"));
            var r = Svc(h).Import(Platform, Token, "main", "log-streaming-1-0-top-findings");
            Assert.False(r.Success);
            Assert.DoesNotContain(h.Requests, x => x.Method == HttpMethod.Patch || x.Method == HttpMethod.Post);
        }

        // ---------- error handling and token hygiene ----------

        [Theory]
        [InlineData(401, "rejected the token")]
        [InlineData(403, "document:documents:write")]
        [InlineData(409, "409")]
        [InlineData(507, "quota")]
        public void Create_errors_are_reported_without_the_token(int status, string expected)
        {
            var h = Server(dt: (req, _) => req.Method == HttpMethod.Get
                ? FakeHandler.Json(HttpStatusCode.NotFound, "{}")
                : FakeHandler.Json((HttpStatusCode)status, "{\"error\":{\"message\":\"boom " + Token + "\"}}"));
            var r = Svc(h).Import(Platform, Token, "main", "log-streaming-1-0-top-findings");
            Assert.False(r.Success);
            Assert.Equal("none", r.Action);
            Assert.Contains(expected, r.Message);
            Assert.DoesNotContain(Token, r.Message);
            Assert.DoesNotContain("SECRETSECRET", r.Message);
        }

        [Fact]
        public void Metadata_401_and_403_stop_before_any_write()
        {
            foreach (var s in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden })
            {
                var h = Server(dt: (_, _) => FakeHandler.Json(s, "{}"));
                var r = Svc(h).Import(Platform, Token, "main", "log-streaming-1-0-top-findings");
                Assert.False(r.Success);
                Assert.DoesNotContain(h.Requests, x => x.Method == HttpMethod.Post || x.Method == HttpMethod.Patch);
            }
        }

        [Fact]
        public void Update_409_explains_the_version_conflict()
        {
            var h = Server(dt: (req, _) => req.Method == HttpMethod.Get
                ? FakeHandler.Json(HttpStatusCode.OK, "{\"type\":\"dashboard\",\"version\":\"3\"}")
                : FakeHandler.Json(HttpStatusCode.Conflict, "{}"));
            var r = Svc(h).Import(Platform, Token, "main", "log-streaming-1-0-top-findings");
            Assert.False(r.Success);
            Assert.Contains("optimistic locking", r.Message);
        }

        [Fact]
        public void Dynatrace_redirect_is_not_followed_and_token_not_leaked()
        {
            var h = Server(dt: (req, _) =>
            {
                var resp = new HttpResponseMessage(HttpStatusCode.Found);
                resp.Headers.Location = new Uri("https://evil.example.com/");
                return resp;
            });
            var r = Svc(h).Import(Platform, Token, "main", "log-streaming-1-0-top-findings");
            Assert.False(r.Success);
            Assert.DoesNotContain(h.Requests, x => x.Uri.Host == "evil.example.com");
        }

        [Fact]
        public void Network_failure_message_does_not_contain_token()
        {
            var h = Server(dt: (_, _) => throw new HttpRequestException("failed for " + Token));
            var r = Svc(h).Import(Platform, Token, "main", "log-streaming-1-0-top-findings");
            Assert.False(r.Success);
            Assert.DoesNotContain(Token, r.Message);
        }

        // ---------- platform URL ----------

        [Theory]
        [InlineData("https://abc12345.apps.dynatrace.com", true)]
        [InlineData("https://abc12345.apps.dynatrace.com/", true)]
        [InlineData("https://abc12345.sprint.apps.dynatracelabs.com", true)]
        [InlineData("http://localhost:8080", true)]
        [InlineData("http://abc12345.apps.dynatrace.com", false)]
        [InlineData("https://abc12345.live.dynatrace.com", false)]
        [InlineData("https://abc12345.apps.dynatrace.com/api", false)]
        [InlineData("https://user:pw@abc12345.apps.dynatrace.com", false)]
        [InlineData("abc12345.apps.dynatrace.com", false)]
        [InlineData("", false)]
        public void Platform_url_validation(string url, bool ok) =>
            Assert.Equal(ok, DashboardService.TryNormalizePlatformUrl(url, out _, out _));

        [Fact]
        public void Live_host_gets_actionable_message_and_no_network_call()
        {
            var h = Server();
            var r = Svc(h).Import("https://abc12345.live.dynatrace.com", Token, "main", "log-streaming-1-0-top-findings");
            Assert.False(r.Success);
            Assert.Contains(".apps.dynatrace.com", r.Message);
            Assert.Empty(h.Requests);
        }

        [Fact]
        public void Empty_token_is_rejected_without_network_call()
        {
            var h = Server();
            Assert.False(Svc(h).Import(Platform, " ", "main", "log-streaming-1-0-top-findings").Success);
            Assert.Empty(h.Requests);
        }

        [Fact]
        public void Description_fits_the_256_char_limit()
        {
            var e = new DashboardService.Entry(new string('a', 90), "n", "", "", "p", new string('f', 64), 1);
            Assert.True(DashboardService.BuildDescription(e, new string('r', 100)).Length <= 256);
            Assert.Contains("sha256=" + new string('f', 64), DashboardService.BuildDescription(e, new string('r', 100)));
        }

        // ---------- public surface ----------

        [Fact]
        public void Public_actions_do_not_throw_on_bad_input()
        {
            var c = new DynatraceConnector();
            var i = c.ImportDashboard("nonsense", "t", null, "x");
            Assert.False(i.Success);
            var p = c.PreviewDashboard("a..b", "x");
            Assert.False(p.Success);
            var l = c.ListDashboardCatalog("a..b", out var ok, out _, out var msg);
            Assert.False(ok);
            Assert.NotEmpty(msg);
            Assert.Empty(l);
        }
    }
}
