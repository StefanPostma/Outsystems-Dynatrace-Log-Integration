# Dynatrace Connector: documentation

An ODC External Logic library with nine server actions. Your app builds simple structures, the connector encodes them as OpenTelemetry (OTLP) protobuf and sends them to Dynatrace, then returns how many records were accepted or rejected. It can also list, preview and import Dynatrace dashboards from the project's public repository.

> ODC external logic is a **Beta Feature** of OutSystems. Terms: https://www.outsystems.com/legal/beta-features-agreement

## What you need

- A Dynatrace environment (a free trial works).
- Two platform tokens, kept apart:
  - **Ingest token**: scopes `openpipeline:logs:ingest`, `openpipeline:traces:ingest`, `openpipeline:metrics:ingest`. Used by `SendLogs`, `SendSpans`, `SendMetrics`, `TestConnection`.
  - **Dashboard token**: scopes `document:documents:read` and `document:documents:write`. Used by `ImportDashboard` only.
- Never hardcode a token, put it in a screenshot, or commit it. Store each one as a secret setting of the consuming app (or the closest secret mechanism your ODC version offers) and pass it into the action at call time. The library stores nothing and never logs the token; its messages are token-free.

## Two URLs, do not mix them

| Used by | Form | Example (placeholder id) |
|---|---|---|
| Sending telemetry (`endpoint`) | the `.live.` OTLP base URL | `https://abc12345.live.dynatrace.com/api/v2/otlp` |
| Importing dashboards (`platformUrl`) | the `.apps.` platform URL | `https://abc12345.apps.dynatrace.com` |

Pass the base URL without `/v1/logs`; the connector adds the signal path.

The `.live.` form is the default for production tenants. Other tenant types use a different domain (for example a `.sprint.dynatracelabs.com` host); copy the host from your own Dynatrace URL, and use no trailing dot or slash. `TestConnection` returns 404 with a hint when the host is wrong.

## Adding browser monitoring (RUM) with the least effort

1. In Dynatrace, create a **Web** frontend with the **Agentless** method (Experience Vitals, New frontend) and copy the JavaScript tag's script URL. Use the `src` URL of the script that ends in `_complete.js`. It already carries the whole agent configuration (cross-origin trace headers, user-interaction capture, beacon address), so you do not need to copy the long inline `<script>` tag with its `data-dtconfig` attributes, and the setting takes only that one URL.
2. Load that script once per page, as early as possible. The simplest way in ODC is a small block placed once in the app's layout that adds a `<script src="..." crossorigin="anonymous">` element to `document.head` when a setting holds the URL (guard it so it is added only once).
3. Single-page route changes, browser calls to the server and JavaScript errors are captured by the script without further code.
4. Frontend and server traces are not linked by Dynatrace on ODC (no OneAgent). See the limitations page for the route-and-time join.

The script URL is configuration, not a secret, but it identifies your tenant: keep it in an app setting, not in source control.

## Rules that apply to every action

- All timestamps are read as **UTC**. Convert local times to UTC before calling; a value without a time zone is treated as UTC.
- Every action is **synchronous**. There is no `Task`/async surface; HTTP calls block inside the library.
- Limits: 5.5 MB for inputs plus outputs of one call, and 95 seconds execution. The connector splits large lists into several requests under the payload limit, but one call must still finish in 95 s. Send in batches of a few hundred records.
- **Redaction is on by default.** Attribute values whose key contains `password`, `secret`, `token`, `authorization`, `apikey`, `credential`, `cookie` and similar are replaced before sending. Pass `Redact = False` only when you are sure.
- 429 and 5xx responses are retried with backoff. Check `SendResult.Success`; it is true only when nothing was rejected.

## Actions

### TestConnection(endpoint, token) : SendResult
Sends an empty OTLP request per signal. No data is stored. Use it on a setup screen.
Example: `endpoint = "https://abc12345.live.dynatrace.com/api/v2/otlp"`, `token = <ingest token from your secret setting>`. Success means HTTP 200 for all three signals; a 401/403 message means the token or scopes are wrong.

### SendLogs(endpoint, token, resource, logs, redact?) : SendResult
- `resource`: `ServiceName = "OrdersApp"`, `ServiceVersion = "12"`, `DeploymentEnvironment = "Development"`, optional `Attributes`.
- `logs`: list of `LogEntry`: `Timestamp` (UTC), `Severity` (`trace|debug|info|warn|error|fatal`), `Body`, optional `TraceId` (32 hex) and `SpanId` (16 hex) to link the log to a trace, `Attributes` (list of `{Key, Value, ValueType}`; ValueType `string|int|double|bool`).
- Example entry: Severity `error`, Body `Payment declined`, attributes `order.id = 1042 (int)`, `test.run.id = run-001`.

### SendSpans(endpoint, token, resource, spans, redact?) : SendResult
Sends **finished** spans: `TraceId`, `SpanId`, optional `ParentSpanId`, `Name`, `Kind` (`internal|server|client|producer|consumer`), `StartTime`/`EndTime` (UTC), `StatusCode` (`unset|ok|error`), `StatusMessage`, `Attributes`. Spans with invalid ids or no name are skipped and counted in `Skipped`.
Take `StartTime` before the work, `EndTime` after, then send. Use `NewTraceContext` for ids.

### SendMetrics(endpoint, token, resource, points, redact?) : SendResult
`MetricPoint`: `Name` (for example `orders.created`), `Unit`, `Description`, `Kind` (`gauge|counter|updowncounter`), `Value`, `Time` (UTC), `StartTime` (counters), `Attributes` (dimensions). **Counters are sent with delta temporality**: `Value` is the change since the last point, not a running total.

### NewTraceContext(sampled?) : TraceContext
Returns `TraceId`, `SpanId`, `Traceparent` and `Sampled`. Put `Traceparent` into the `traceparent` header of outgoing REST calls so Dynatrace connects the services into one trace.

### ParseTraceparent(traceparent) : isValid, traceId, spanId, sampled
Reads an incoming `traceparent` header. `isValid` is false when the value is malformed.

### ListDashboardCatalog(gitRef) : list of CatalogEntry, success, resolvedRef, message
Lists importable dashboards. `gitRef` empty or `latest` means the newest release tag; a tag or a branch such as `main` also works. Each entry has `Id`, `Name`, `Track`, `Platform`, `Path`, `Sha256`, `Tiles`.

### PreviewDashboard(gitRef, dashboardId) : DashboardPreview
Fetches the dashboard, verifies its SHA-256 against the catalog and returns the tile count and **every DQL query**. Changes nothing. Always show this to the person who will confirm the import.

### Bundled ODC dashboards
The catalog includes seven dashboards in the `odc` track, built for the fields this connector sends: 1.0 Service Overview, 1.1 Action Details, 2.0 Logs and Errors, 2.1 Error Raw Data, 2.2 Error Deep Dive, 3.0 Frontend and Correlation, 3.1 Session Detail. Import all seven so the drill-down links work (right-click a table cell and use the link entries). Pick your service and frontend in the variables at the top.

### ImportDashboard(platformUrl, token, gitRef, dashboardId) : ImportResult
Imports through the Dynatrace Document API after verifying the checksum. `Action` is `created`, `updated` (same dashboard imported before) or `none`. Needs the dashboard token, not the ingest token.
Example: `platformUrl = "https://abc12345.apps.dynatrace.com"`, `gitRef = ""` (latest release), `dashboardId = <CatalogEntry.Id>`.

## Verify in Dynatrace

Tag test data with an attribute such as `test.run.id` and query it, for example:

```
fetch logs | filter test.run.id == "run-001" | sort timestamp desc
fetch spans | filter test.run.id == "run-001"
timeseries sum(orders.created), filter: test.run.id == "run-001"
```

Data usually appears within a minute.

## Publisher and support

Published by Vinceste IT, https://vinceste.nl. Source code, issue tracker and the end-to-end test runbook: https://github.com/StefanPostma/Outsystems-Dynatrace-Log-Integration (folder `odc-connector/`). Not an official OutSystems or Dynatrace product.

## Licence

GNU General Public License v3.0. See `LICENSE` in the `odc-connector/` folder of the repository.
