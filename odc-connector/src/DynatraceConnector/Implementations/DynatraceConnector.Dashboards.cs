using OutSystemsDynatrace.Connector.Dashboards;

namespace OutSystemsDynatrace.Connector
{
    public partial class DynatraceConnector
    {
        public IEnumerable<CatalogEntry> ListDashboardCatalog(string? gitRef, out bool success, out string resolvedRef, out string message)
        {
            var r = DashboardService.Default().ListCatalog(gitRef);
            success = r.Success;
            resolvedRef = r.ResolvedRef;
            message = r.Message;
            return r.Entries.Select(e => new CatalogEntry
            {
                Id = e.Id, Name = e.Name, Track = e.Track, Platform = e.Platform, Path = e.Path, Sha256 = e.Sha256, Tiles = e.Tiles,
            }).ToList();
        }

        public DashboardPreview PreviewDashboard(string? gitRef, string dashboardId)
        {
            var r = DashboardService.Default().Preview(gitRef, dashboardId);
            return new DashboardPreview
            {
                Success = r.Success, ResolvedRef = r.ResolvedRef, Name = r.Name, Tiles = r.Tiles,
                Queries = r.Queries, ChecksumOk = r.ChecksumOk, Message = r.Message,
            };
        }

        public ImportResult ImportDashboard(string platformUrl, string token, string? gitRef, string dashboardId)
        {
            var r = DashboardService.Default().Import(platformUrl, token, gitRef, dashboardId);
            return new ImportResult { Success = r.Success, Action = r.Action, DocumentId = r.DocumentId, ResolvedRef = r.ResolvedRef, Message = r.Message };
        }
    }
}
