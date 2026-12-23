# App Spec: Dynatrace Console

> Text-only spec for the ODC Mentor build (outsystems-spec-driven-build). Build in two parts: data model first, then screens. The app depends on the external library DynatraceConnector, which must be published and released before the build starts.

## 1. Overview

**Purpose:** A small admin web app where an administrator connects an ODC stage to a Dynatrace environment, tests the connection, then browses the dashboards published in the project repository, previews every DQL query, and imports or updates them in Dynatrace. It keeps a history of imports.

**Target users:** Platform administrators who own the Dynatrace connection for this ODC stage.

**Target app:** Dynatrace Console (new)

**Style direction:** Apply OutSystems UI defaults

---

## 2. Roles

- **Admin**: opens every screen, edits the connection settings, tests the connection, previews and imports dashboards, reads the import history.

---

## 3. Data model

### Entities

| Entity | Attributes (name, type, constraint) | Relationships |
|---|---|---|
| ConnectionSettings | Id (Long Integer, mandatory, auto number), Label (Text, max 100, mandatory), OtlpEndpoint (Text, max 300, mandatory, form https://ENVIRONMENT-ID.live.dynatrace.com/api/v2/otlp), PlatformUrl (Text, max 300, mandatory, form https://ENVIRONMENT-ID.apps.dynatrace.com), DefaultGitRef (Text, max 100, default latest), LastTestOk (Boolean), LastTestAt (Date Time), LastTestMessage (Text, max 500), UpdatedAt (Date Time, mandatory), UpdatedBy (User Identifier) | none. Only one row is used. |
| ImportedDashboard | Id (Long Integer, mandatory, auto number), CatalogId (Text, max 200, mandatory, unique), Name (Text, max 200, mandatory), ResolvedRef (Text, max 100), Sha256 (Text, max 64), DocumentId (Text, max 100), ImportedAt (Date Time, mandatory), ImportedBy (User Identifier) | none |
| ImportHistory | Id (Long Integer, mandatory, auto number), CatalogId (Text, max 200, mandatory), Name (Text, max 200), RequestedRef (Text, max 100), ResolvedRef (Text, max 100), Outcome (Text, max 20, mandatory: created, updated, failed), Message (Text, max 500), DocumentId (Text, max 100), PerformedAt (Date Time, mandatory), PerformedBy (User Identifier) | CatalogId references ImportedDashboard.CatalogId (by value, no foreign key) |

### Static enums

| Enum | Values |
|---|---|
| ImportOutcome | created, updated, failed |

### Where the tokens are kept (decision)

The Dynatrace tokens are NOT stored in any entity and never shown in a screen. Use two ODC **secret settings** (app settings of type Secret) in this app: IngestToken (scopes openpipeline:logs:ingest, openpipeline:traces:ingest, openpipeline:metrics:ingest) and DocumentToken (scopes document:documents:read and document:documents:write). They are set per stage in ODC Portal and read only inside server actions. The screens show only whether each secret is set (not empty), never its value, and tell the admin to set them in ODC Portal.
Uncertainty to confirm before build: that ODC Secret-type settings exist in the tenant's ODC version, that Mentor can create them, and that they can be read from a server action. If Mentor cannot create them, create the two settings by hand in ODC Studio and Portal. Fallback only if secrets are unavailable: a normal site property with Is Secret, never a database column.

---

## 4. Screens + RBAC

| Screen | Purpose | Accessible by (roles) |
|---|---|---|
| ConnectionSetup | Edit ConnectionSettings, show whether each token secret is set, Test connection button that calls TestConnection and stores the result | Admin |
| DashboardCatalog | List the catalog with a platform filter (all, outsystems11, any) and a git ref field (default latest). Each row shows name, track, platform, tiles, imported or not and update available. Buttons Preview, Import or Update | Admin |
| DashboardPreview | Shows name, tile count, checksum result, resolved ref and every DQL query in a list. Buttons Back and Import or Update, which open a confirmation step | Admin |
| ImportHistory | Table of ImportHistory, newest first, with a filter on outcome | Admin |

Navigation: a left menu with ConnectionSetup, DashboardCatalog and ImportHistory. DashboardPreview is reached from the catalog only. Every screen requires the Admin role; no screen is anonymous.

---

## 5. Server actions

- **GetSettings()** returns ConnectionSettings (creates an empty row when none exists).
- **SaveSettings(settings: ConnectionSettings)** validates that OtlpEndpoint contains .live. and PlatformUrl contains .apps., then saves and sets UpdatedAt and UpdatedBy.
- **TestConnectionAction()** reads the settings and the IngestToken secret, calls DynatraceConnector TestConnection(OtlpEndpoint, IngestToken), stores LastTestOk, LastTestAt and LastTestMessage, and returns the SendResult message. It never returns or logs the token.
- **LoadCatalog(gitRef: Text, platformFilter: Text)** calls ListDashboardCatalog(gitRef), applies the platform filter, joins with ImportedDashboard by CatalogId to flag imported and update available (the catalog Sha256 differs from the stored Sha256), and returns the list plus ResolvedRef and message.
- **PreviewAction(gitRef, dashboardId)** calls PreviewDashboard and returns the DashboardPreview.
- **ImportAction(gitRef, dashboardId)** reads the settings and the DocumentToken secret, calls ImportDashboard(PlatformUrl, DocumentToken, gitRef, dashboardId), then upserts ImportedDashboard and always writes one ImportHistory row (outcome created, updated or failed). It refuses to run unless the caller has the Admin role.

Calls to the library return a result structure with a Success flag; show Message on failure and do not raise an exception for an expected failure.

---

## 6. Integrations

- **DynatraceConnector**: External Logic library (ODC external library, C#), consumed as a dependency. Actions used: TestConnection, ListDashboardCatalog, PreviewDashboard, ImportDashboard. Outbound HTTPS goes to the Dynatrace tenant and to raw.githubusercontent.com (public repository, no token).

---

## 7. UI/UX direction

- Theme: OutSystems UI defaults
- Layout style: Dashboard with sidebar nav
- Mobile-responsive: Desktop-only
- Confirmation: Import and Update open a confirmation dialog that names the dashboard, the resolved ref and the target Dynatrace URL, with Cancel and Confirm. Nothing is written to Dynatrace before Confirm.

---

## 8. Out of scope

- Sending application telemetry (SendLogs, SendSpans, SendMetrics); this app only manages the connection and dashboards.
- Storing tokens in any entity, screen, log or exported file.
- Multiple Dynatrace environments per stage; one connection row only.
- Deleting dashboards in Dynatrace; import and update only.
- End-user or Anonymous screens, and multi-tenant data isolation.

---

## 9. Acceptance criteria

- An Admin can save the two URLs and see that both token secrets are set, without ever seeing a token value.
- Test connection shows success or the exact failure message and stores the result.
- The catalog lists every dashboard, filters by platform, and flags imported and update available.
- Preview shows every DQL query of the chosen dashboard and the checksum result.
- Import and Update require the confirmation dialog, then show the outcome and add an ImportHistory row.
- A user without the Admin role cannot open any screen.

---

## 10. Notes for Mentor

- Build the data model, including the two Secret settings if possible, in part 1 and the screens in part 2.
- Skip sample data; the tables start empty and no Bootstrap timer is wanted.
- Treat all library results defensively: Success false means show Message, not an error page.
- Never write a token value to any log, entity or screen.
