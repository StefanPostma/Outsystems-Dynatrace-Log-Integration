# ODC → Dynatrace connector: reuse analysis and design

Status: **design only, nothing built or installed.** Date: 2026-12-23. Decision taken: option B (custom connector), plus a configuration app that imports the Dynatrace dashboards from this repo (scope v2 below).

Goal: get **logs, traces and metrics** from OutSystems Developer Cloud (ODC) apps into Dynatrace,
where the platform allows it.

This repo today targets OutSystems 11 (log streaming and Logstash). ODC is a different platform:
the O11 setup guides do not apply, and the O11 field names (`outsystems.log.type` and friends) are
not emitted by ODC.

## What the platform gives us

| Route | Signals | Status on the test tenant |
|---|---|---|
| ODC **App Analytics Stream** add-on (native, OpenTelemetry format) | logs, traces, metrics | Listed under Subscription → Add-ons as **Not subscribed**. Setup docs not readable without the add-on, field names unknown. |
| Forge **OTelLogExporter** (Xebia, v0.1.0, May 2025) | logs only | Not installed. Read from its Forge documentation. |
| Forge **Dynatrace** (OutSystems Labs, v0.1.0, Oct 2023) | frontend monitoring of Reactive Web and Mobile apps | Not installed, documentation not read yet. |
| Custom connector (this design) | logs, traces, metrics | Not built. |

### What OTelLogExporter does and does not do

- It is one server action, `CustomLogsToOtelJson`: input is a JSON text of custom logs, output is an
  OTLP **JSON** text. It **sends nothing**. The app still needs its own HTTP call.
- Fixed input shape (Id, Message, Level, Category, Source, Timestamp, UserId, Environment, Platform,
  Module, TraceId, SpanId). Output attributes are those names in lower camel case, with
  `service.name = ODCLogTraceService`. No OutSystems or OTel semantic-convention names.
- Logs only. It carries a trace ID and span ID that the caller supplies, and creates no spans or metrics.
- Its limitations page: no input validation, ISO 8601 timestamps only.

### What Dynatrace accepts

From the Dynatrace OTLP API docs:

- OTLP over **HTTP** only, no gRPC.
- **Binary protobuf only.** The docs state that JSON is not supported. The exporter's JSON output
  therefore cannot be posted to `/api/v2/otlp/v1/logs` directly.
- Endpoint: `https://<env-id>.live.dynatrace.com/api/v2/otlp/v1/{logs,traces,metrics}`. Not the
  `.apps.` host.
- Auth: platform token as `Authorization: Bearer`, scopes `openpipeline:logs:ingest`,
  `openpipeline:metrics:ingest`, `openpipeline:traces:ingest`. The existing Collector config in this
  repo uses an `Api-Token` header with `logs.ingest`. Check which one the target tenant accepts
  before reusing it.
- Metrics need delta temporality.

## What we can reuse from this repo

| Asset | Reuse | Notes |
|---|---|---|
| `Documentation/OTEL-Field-Mapping.md` as the contract | Pattern only | ODC needs its own mapping section. Write it from real data, not from the O11 table. |
| `log-streaming/request-metric/otel-collector-config.yaml` | Yes, as the Collector option | It has the `otlphttp/dynatrace` exporter and OTTL transforms. A Collector turns OTLP JSON or gRPC into protobuf over HTTP. |
| OpenPipeline rule docs | Yes | Normalizing ODC attribute names after ingest, no code in ODC. |
| `tools/demo-data/generate_demo_logs.py` | Adapt | Generate ODC-shaped logs, traces and metrics to test dashboards before any ODC data exists. |
| Dashboards | Not yet | Every query depends on O11 field names. Rebuild after the ODC field set is known. |

## Design options

**A. Forge exporter plus an OpenTelemetry Collector.** The app builds logs JSON, calls
`CustomLogsToOtelJson`, and POSTs the result to a Collector, which forwards protobuf to Dynatrace.
Logs only unless the app also hand-builds OTLP JSON for spans and metrics. Needs a Collector hosted
somewhere ODC can reach. Good for a quick test of the Forge component, weak for the three-signal goal.

**B. Custom connector (recommended for the goal).** A C# external library (ODC External Logic)
with three actions that take simple structures and send OTLP protobuf straight to Dynatrace:

- `SendLogs(records, resource, endpoint, token)`
- `SendSpans(spans, resource, endpoint, token)`
- `SendMetrics(points, resource, endpoint, token)` with delta temporality

Notes:
- Build the protobuf with the OpenTelemetry protocol packages instead of hand-writing the encoding.
- The token and endpoint arrive as parameters from the calling app, which keeps them in an ODC
  secret or setting. They are never stored in the library or the repo.
- Stateless by design: each call is one batch. Retries and batching are the caller's job.
- Spans: the library receives finished spans (name, start, end, parent, attributes, status). The
  caller propagates the W3C `traceparent` header on outgoing REST calls so Dynatrace can connect
  traces across services.
- Runtime limits to design around: 95 s execution, 1 GB memory, 5.5 MB payload.

**C. Native App Analytics Stream.** Best fidelity if the tenant is subscribed, because it exports
platform telemetry without custom instrumentation. Blocked today by the missing subscription, so
this is a licensing decision, not something to build.

**Recommendation:** B for the real connector, A as a short test of the Forge component, C if the
subscription is ever added. A and B can share the same Dynatrace token and OpenPipeline rules.

## Signal coverage, honestly

| Signal | Source | Limit |
|---|---|---|
| Logs | App code calling `SendLogs` (a logging wrapper action) | Only what the app emits. Platform logs shown in ODC Portal are **not** reachable this way. |
| Traces | App code calling `SendSpans` around actions and REST calls | Manual instrumentation. No automatic spans. |
| Metrics | App code or a Timer calling `SendMetrics` (counters, gauges) | Same. No platform metrics. |

Anything that needs platform-level telemetry needs option C.

## Proposed attribute set (to be confirmed against real data)

Use OpenTelemetry semantic conventions first, so Dynatrace features work without custom mapping:
`service.name` (app name), `deployment.environment`, `service.version` (revision), `code.function`,
`exception.message`, `exception.stacktrace`, `http.request.method`, `url.full`, `trace_id`, `span_id`.
Add `outsystems.*` only where no convention fits, such as `outsystems.module` or `outsystems.asset.key`.
The O11 `outsystems.log.type` has no ODC equivalent yet, so do not carry it over blindly.

## Staged test plan

Every stage that changes the ODC tenant needs explicit approval first. Stages 1 and 2 change nothing
in ODC.

1. **Offline.** Extend the demo generator to emit ODC-shaped logs, traces and metrics. Validate OTLP
   parsing and DQL in a Dynatrace test tenant.
2. **Forge exporter, conversion only.** Compare its JSON output with the OTLP structure Dynatrace
   expects. This needs the component installed in ODC (stage 3).
3. **Install OTelLogExporter** into the Development environment and call it from a small test app.
   Tenant change: Forge install, plus one app created and published through Mentor.
4. **Prototype connector B** with `SendLogs` only. Tenant change: external library upload and publish.
5. **Add traces, then metrics.** Verify trace linking and delta temporality in Dynatrace.
6. **Dashboards and field mapping** from the real data.

## Open questions

- Can ODC external logic make outbound HTTPS calls to `*.live.dynatrace.com`? Untested. A Private
  gateway is subscribed on this tenant but is for private networks, not needed for this.
- Where should the ingest token live in ODC? A secret setting is likely, unverified.
- Does the `Dynatrace` Forge component (frontend monitoring) still work with current ODC? It dates
  from 2023 and targets O11-style Reactive apps. Read its documentation before relying on it.
- ~~Which token type does the target Dynatrace tenant accept for OTLP?~~ Answered on 2026-12-23: a platform token as `Authorization: Bearer` was accepted for logs, traces and metrics on a Dynatrace test tenant. Whether an `Api-Token` also works was not tested.

## Scope v2: connector plus dashboard importer

Two ODC assets, shipped together:

1. **`DynatraceConnector` (External Logic library, C#).** Sends logs, traces and metrics, and calls the
   Dynatrace Document API. Reusable by any ODC app.
2. **`Dynatrace Console` (ODC web app).** Where an admin enters the Dynatrace tenant URL and token,
   tests the connection, then browses, previews, imports and updates dashboards.

### Capabilities beyond the Forge exporter

| Area | OTelLogExporter | DynatraceConnector |
|---|---|---|
| Signals | logs | logs, traces, metrics |
| Delivery | none, returns JSON | sends to Dynatrace as protobuf, returns per-record accepted and rejected counts |
| Naming | fixed custom names | OpenTelemetry semantic conventions plus `outsystems.*` |
| Tracing | caller supplies IDs | generates and parses W3C `traceparent`, builds spans with parent links |
| Errors | text message | maps exceptions to `exception.*`, severity mapping, status codes |
| Resilience | none | chunking under the 5.5 MB payload limit, retry with backoff on 429 and 5xx |
| Safety | none | attribute redaction (configurable patterns), log level filter, sampling for spans |
| Operations | none | `TestConnection` action, token scope check, clear error text |
| Dashboards | none | list, preview, import and update dashboards through the Document API |

### API shape forced by external logic types

External logic allows only text, numbers, booleans, dates, binary, `[OSStructure]` structs and lists.
No dictionaries, classes, `Task` or enums. So:

- Attributes are a list of `{Key, Value, Type}` structs, not a map.
- Every action is **synchronous**; HTTP calls block inside the implementation.
- Spans are sent as finished spans; the library keeps no state between calls.
- Dynatrace URL and token are **parameters** on each call. The calling app reads them from its own
  secret setting. The library never stores them.

Planned actions: `SendLogs`, `SendSpans`, `SendMetrics`, `NewTraceContext`, `ParseTraceparent`,
`TestConnection`, `ListDashboardCatalog`, `PreviewDashboard`, `ImportDashboard`.

### Dashboard importer

- **Source.** The catalog is a `dashboards/catalog.json` file in this repo, listing each dashboard with
  its track (OutSystems 11 log streaming, Logstash, ODC, shared), file path, required fields and a
  SHA-256 checksum. Not yet created.
- **Fetching.** Only `raw.githubusercontent.com` for this repository. The public repo needs no GitHub
  token.
- **"Latest" means latest release tag by default**, with the checksum verified before import. A
  user can opt in to `main`. Reason: the Console runs with a token that can write documents in the
  user's Dynatrace tenant, so unreviewed remote content should not flow in silently.
- **Preview before import.** Show the dashboard name, tile count and every DQL query. Import only
  after the user confirms. Imported dashboards are tagged with the catalog version so the Console can
  offer updates.
- **Dynatrace token.** The Document API needs a separate scope from ingest. Use two tokens: an ingest
  token (`openpipeline:*:ingest`) for telemetry, and an admin token with document read and write
  scopes only for the Console. Check exact scope names in the Dynatrace docs when building.
- **ODC dashboards do not exist yet.** The repo's dashboards use OutSystems 11 field names. The
  importer ships first with the existing ones, marked as OutSystems 11. ODC dashboards follow once
  real ODC data shows the field set.

### Build and test constraints

- This machine has Docker but **no .NET SDK**. Build and unit tests can run in the official
  `mcr.microsoft.com/dotnet/sdk:10.0` container. That image has to be downloaded first.
- The library targets .NET 10 and uses the OutSystems External Libraries SDK.
- External logic is a **Beta Feature** (terms: https://www.outsystems.com/legal/beta-features-agreement).
- Publishing to Forge is done by the repo owner from their own Forge account. It is not part of what
  the tooling here does.

### Revised stages

1. Repo only: layout, catalog format, protobuf and OTLP mapping unit tests (in a container), demo
   generator for ODC-shaped data.
2. Prototype `SendLogs` and `TestConnection`; upload to the Development environment (tenant change).
3. Verify outbound HTTPS from ODC to Dynatrace with a probe action.
4. Traces and metrics.
5. Console app and dashboard importer.
6. ODC dashboards from real data, then Forge submission by the owner.
