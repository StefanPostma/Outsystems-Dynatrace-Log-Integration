// OWNER: dashboards agent. Replace the NotImplementedException bodies; keep signatures identical to IDynatraceConnector.
namespace OutSystemsDynatrace.Connector
{
    public partial class DynatraceConnector
    {
        public IEnumerable<CatalogEntry> ListDashboardCatalog(string? gitRef, out bool success, out string resolvedRef, out string message) => throw new NotImplementedException();
        public DashboardPreview PreviewDashboard(string? gitRef, string dashboardId) => throw new NotImplementedException();
        public ImportResult ImportDashboard(string platformUrl, string token, string? gitRef, string dashboardId) => throw new NotImplementedException();
    }
}
