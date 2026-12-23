using Xunit;

namespace OutSystemsDynatrace.Connector.UnitTests
{
    /// <summary>
    /// Runs the public dashboard actions against the real GitHub repository and a real Dynatrace tenant.
    /// Skipped unless DT_PLATFORM_URL (https://&lt;environment-id&gt;.apps.dynatrace.com) and DT_DOC_TOKEN (a platform
    /// token with document:documents:read and document:documents:write) are set. Never put the token in the repo.
    /// DT_GIT_REF (optional, default main) is the branch or tag the catalog is read from.
    /// DT_DASHBOARD_ID (optional) is the catalog id to import; default is the dashboard with the fewest tiles.
    /// DT_RESULT_FILE (optional) receives a short result line without secrets.
    /// The imported dashboard stays in the tenant: delete it afterwards by its document id.
    /// </summary>
    public class DashboardLiveSmokeTests
    {
        [Fact]
        public void List_preview_and_import_work_against_live_services()
        {
            var platformUrl = Environment.GetEnvironmentVariable("DT_PLATFORM_URL");
            var token = Environment.GetEnvironmentVariable("DT_DOC_TOKEN");
            Assert.SkipUnless(!string.IsNullOrWhiteSpace(platformUrl) && !string.IsNullOrWhiteSpace(token), "DT_PLATFORM_URL and DT_DOC_TOKEN are not set.");
            var gitRef = Environment.GetEnvironmentVariable("DT_GIT_REF") ?? "main";

            var connector = new DynatraceConnector();

            var catalog = connector.ListDashboardCatalog(gitRef, out var listed, out var resolvedRef, out var listMessage).ToList();
            Assert.True(listed, $"catalog: {listMessage}");
            Assert.NotEmpty(catalog);

            var wanted = Environment.GetEnvironmentVariable("DT_DASHBOARD_ID");
            var smallest = string.IsNullOrWhiteSpace(wanted)
                ? catalog.OrderBy(e => e.Tiles).First()
                : catalog.Single(e => e.Id == wanted);
            var preview = connector.PreviewDashboard(gitRef, smallest.Id);
            Assert.True(preview.Success, $"preview: {preview.Message}");
            Assert.True(preview.ChecksumOk, "checksum did not match the catalog");

            var first = connector.ImportDashboard(platformUrl!, token!, gitRef, smallest.Id);
            Assert.True(first.Success, $"import: {first.Message}");
            Assert.Contains(first.Action, new[] { "created", "updated" });
            Assert.False(string.IsNullOrEmpty(first.DocumentId));

            var second = connector.ImportDashboard(platformUrl!, token!, gitRef, smallest.Id);
            Assert.True(second.Success, $"re-import: {second.Message}");
            Assert.Equal("updated", second.Action);
            Assert.Equal(first.DocumentId, second.DocumentId);
            Assert.DoesNotContain(token!, second.Message ?? "");

            var resultFile = Environment.GetEnvironmentVariable("DT_RESULT_FILE");
            if (!string.IsNullOrWhiteSpace(resultFile))
                File.WriteAllText(resultFile, $"catalog={catalog.Count} ref={resolvedRef} dashboard={smallest.Id} name={smallest.Name} tiles={preview.Tiles} first={first.Action} second={second.Action} docId={first.DocumentId}\n");
        }
    }
}
