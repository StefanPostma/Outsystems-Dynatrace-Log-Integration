# Install and test on an ODC Development environment

> ODC external logic is a **Beta Feature** of OutSystems ([terms](https://www.outsystems.com/legal/beta-features-agreement)).

Every step marked **GATE** changes the ODC tenant. Stop there, state exactly what will be written and where, and continue only after the tenant owner says yes for that step. A yes for one gate is not a yes for the next. Steps without a gate are read-only or local.

Never paste a Dynatrace token into a chat, a prompt, a file in the repo or a screenshot. Tokens go only into ODC secret settings (step 8) and into your own shell for the optional smoke test.

## 0. Before you start (local, no gate)

1. `cd odc-connector && docker run --rm -v "$PWD":/work -v nuget-cache:/root/.nuget/packages -w /work mcr.microsoft.com/dotnet/sdk:10.0 dotnet test`. Check: all tests pass (the live smoke test is skipped unless `DT_OTLP_ENDPOINT` and `DT_TOKEN` are set).
2. `./tools/package.sh`. Check: it prints `OK: package looks valid`, the zip is a few hundred KB, and the root listing shows `DynatraceConnector.dll`, `DynatraceConnector.deps.json`, `Google.Protobuf.dll` and `OutSystems.ExternalLibraries.SDK.dll` with no wrapping folder.
3. Create two Dynatrace platform tokens in a **test** Dynatrace environment: an ingest token (`openpipeline:logs:ingest`, `openpipeline:traces:ingest`, `openpipeline:metrics:ingest`) and a dashboard token (`document:documents:read`, `document:documents:write`). Short expiry (7 days) is enough.

## 1. Read the tenant (no gate)

List the external libraries and the apps in the Development environment. Check: no library named `DynatraceConnector` exists yet (if one does, the upload creates a new revision of it, and you must say so at the gate). Note the Development environment key.

## 2. Upload the library — GATE

Confirm: "upload external library DynatraceConnector from `dist/DynatraceConnector.zip` to the Development environment, as a new library / as a new revision of the existing one".
After: poll the operation to a terminal state. Check: status is ready for review, the library key is as expected (same key as an existing library means a revision), and the validation log has no errors. If validation fails, read the operation logs; common causes are a wrapped zip folder, an unsupported type, or a missing icon.

## 3. Publish the library — GATE

Confirm: "publish external library DynatraceConnector" (new library or new revision). Check: poll to published, then list the library's actions. Expect the nine actions: `NewTraceContext`, `ParseTraceparent`, `SendLogs`, `SendSpans`, `SendMetrics`, `TestConnection`, `ListDashboardCatalog`, `PreviewDashboard`, `ImportDashboard`, plus the structures. Check the icon and description show in ODC Portal.

## 4. Release a version of the library — GATE

ODC Studio lists only released (version-tagged) revisions as dependencies. Confirm: "release the published revision of DynatraceConnector as version 0.1.0". Check: the version appears in the library's revision list.

## 5. Create the test app — GATE

Confirm: "create a new Web app named Dynatrace Connector Test in portfolio PORTFOLIO, from the standard template". Check the app exists after its first publish; apps cannot be listed before that. Never repeat a creation whose result you did not see.

## 6. Reference the library from the app — GATE (app publish)

Add DynatraceConnector 0.1.0 as a dependency of the test app, then publish the app. Confirm each: "add the dependency", "publish app Dynatrace Connector Test". Check: publish reaches success, and the app's live revision equals the published revision.

## 7. Build the test logic (in the app)

Test app outline (build with Mentor or by hand, each change published only after its own confirmation):

- Site settings (type Secret where available): `IngestToken`. Plain settings: `OtlpEndpoint` (`https://ENVIRONMENT-ID.live.dynatrace.com/api/v2/otlp`), `ServiceName` (`dynatrace-connector-test`).
- Screen `Home` with four buttons and a result text: **Test connection**, **Send test logs**, **Send test spans**, **Send test metrics**. Each calls a server action that reads the settings, builds the structures and shows `SendResult.Success`, `Accepted`, `Rejected`, `Skipped`, `HttpStatus` and `Message`.
- Each action creates `test.run.id = "run-" + a timestamp` once per click and adds it as an attribute to every record, so the data is easy to find. Use the same TraceId for the log, the span and the metric exemplar of one click, from `NewTraceContext`.
- `SendLogs`: three entries (info, warn, error) with `Timestamp` in UTC, `TraceId`/`SpanId` from `NewTraceContext`.
- `SendSpans`: a parent span (`Kind = server`) and a child span (`Kind = client`, `ParentSpanId` set), one with `StatusCode = error`.
- `SendMetrics`: a gauge `test.queue.depth` and a counter `test.orders.created` (delta), both with `test.run.id` as a dimension.
- Never log or display the token.

## 8. Set the token — GATE (tenant configuration)

Set `IngestToken` in ODC Portal for the Development stage by hand (the Portal is the place for secret values; do not paste it in a chat). Confirm the setting write with the owner. Check: the setting shows as set, not its value.

## 9. Run the tests

1. **Test connection.** Expect Success with HTTP 200 for each signal. A 401 or 403 means a wrong token or missing scope; a connection error or timeout means the ODC runtime cannot reach `*.live.dynatrace.com` (record this: it is the open question "outbound HTTPS from ODC").
2. **Send test logs, spans, metrics.** Expect `Success = true`, `Rejected = 0`, `Accepted` equal to the number sent.
3. Check the ODC Portal logs of the test app and of the library for errors. Neither may contain the token.
4. Negative tests: a wrong token (expect a clear 401/403 message, not an exception); an invalid `SpanId` (expect `Skipped = 1`); an attribute named `password` (expect the value to arrive redacted).

## 10. Verify in Dynatrace (DQL)

Use your own `test.run.id` value. Data normally appears within a minute. Check the exact field names in your tenant if a query returns nothing.

```
// logs
fetch logs
| filter test.run.id == "run-20261223-1"
| fields timestamp, loglevel, content, trace_id, span_id, service.name
| sort timestamp desc

// spans
fetch spans
| filter test.run.id == "run-20261223-1"
| fields start_time, span.name, span.kind, duration, trace.id, span.id, span.parent_id, request.is_failed
| sort start_time asc

// metrics (delta counter and gauge)
timeseries {orders = sum(test.orders.created), depth = avg(test.queue.depth)},
  filter: test.run.id == "run-20261223-1", from: now()-30m
```

Check: the log's `trace_id` equals the spans' `trace.id`; the child span's `span.parent_id` is the parent span id; the error span shows as failed; the counter sums to what you sent (delta, not cumulative).

## 11. Dashboards (optional, needs the Console app)

Build the Dynatrace Console from `console/SPEC.md` (two Mentor parts, data model then screens, each published after its own GATE). Set `DocumentToken` as in step 8. Check: Test connection, catalog list with checksums, Preview shows every DQL query, Import (GATE: it writes a dashboard to Dynatrace) creates the dashboard, a second Import reports `updated`. Remember the dashboards use OutSystems 11 field names and will not show data sent by this connector.

## Rollback and what is hard to undo

| Step | Undo |
|---|---|
| Upload, publish of the library | Easy to reverse in effect: delete the library (the MCP can delete external libraries). A library that apps still reference cannot be removed until they stop using it. A new upload of the same name only adds a revision. |
| Release (version tag) of the library | **Hard to undo.** Version tags stay in the revision history. |
| Test app creation | **Cannot be deleted through the MCP.** Delete it in ODC Portal or Studio. A failed creation can leave an app behind; look before retrying. |
| App publish | A revision stays in history. Roll the stage back with a deployment rollback, or publish a fixed revision. |
| Secret setting | Easy: clear or change it in ODC Portal. Revoke the Dynatrace token as well. |
| Dashboard import into Dynatrace | Delete the dashboard in Dynatrace. The import only creates or updates documents it owns (it never deletes). |
| Promotion to another stage | Not part of this plan. Do not promote before step 10 passes. |

After testing, revoke or let expire the test tokens.

## Forge submission checklist (repo owner, from your own Forge account)

- [ ] Licence chosen and `LICENSE` added (see `forge/LICENSE-NOTE.md`).
- [ ] Version number set and `forge/release-notes.md` updated.
- [ ] All unit tests pass; the package was built with `tools/package.sh`; steps 2 to 10 above passed on a Development environment.
- [ ] Library published with a name, description and the 256 x 256 icon (all verified by `OdcContractTests`).
- [ ] Listing text from `forge/summary.md`, `documentation.md`, `limitations.md`, with the Beta Feature notice and terms link.
- [ ] No tenant names, tokens or personal data in the package, docs or screenshots.
- [ ] Support contact and a link to the source repository.
- [ ] Screenshots of the Console app and of a Dynatrace result, with any tenant names removed.
- [ ] Re-check the current Forge submission requirements in the Forge portal before you submit; they can change.
