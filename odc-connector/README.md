# ODC → Dynatrace connector

Sends logs, traces and metrics from OutSystems Developer Cloud (ODC) apps to Dynatrace over
OpenTelemetry, and (planned) imports the Dynatrace dashboards from this repository.
Design and reasoning: [Documentation/ODC-Connector-Design.md](../Documentation/ODC-Connector-Design.md).

> ODC external logic is a **Beta Feature** of OutSystems
> ([terms](https://www.outsystems.com/legal/beta-features-agreement)). The library is built, tested
> locally, and has been installed and run in an ODC development environment (logs, spans and metrics
> reach Dynatrace; browser RUM was validated with a demo app).

Maintained by [Vinceste IT](https://vinceste.nl). Source and issues:
[the repository](https://github.com/StefanPostma/Outsystems-Dynatrace-Log-Integration) (folder `odc-connector/`).

## Status

| Stage | State |
|---|---|
| Encoding core (logs, spans, metrics), W3C `traceparent`, redaction, batching | Done, unit tested |
| `SendLogs`, `SendSpans`, `SendMetrics`, `TestConnection` | Done, unit tested, checked live against a Dynatrace test tenant |
| `ListDashboardCatalog`, `PreviewDashboard`, `ImportDashboard` | Done, unit tested with fakes only. Not yet run against a live Document API or live GitHub |
| Forge packaging (`tools/package.sh`), listing text in `forge/`, Console app spec in `console/` | Done |
| Install and run inside ODC, outbound HTTPS check | Done in a development environment; end-to-end runbook in `tests/e2e/RUM-TRACE-CORRELATION.md` |
| Console app (Dynatrace credentials, dashboard import UI) | Spec only |

Safety properties: the token is only sent to `*.dynatrace.com` and `*.dynatracelabs.com` hosts on the
default port (loopback is allowed for tests). Dashboards are fetched only from `raw.githubusercontent.com`
and `api.github.com` (the latter for resolving `latest`, which is rate limited to 60 calls per hour per IP
without a token), only from `dashboards/` JSON paths listed in the catalog, and are verified against the
catalog's SHA-256 before import. `latest` means the newest release tag and fails when there is none; pass
`main` explicitly for the unreleased branch. Because the catalog and dashboards come from the same ref,
the checksum detects accidental drift, not a compromised repository: prefer release tags. Sends are
retried only on 429, 5xx and connection errors, never after a timeout, to avoid storing a batch twice.
Redaction matches attribute keys only; secrets inside log bodies are not detected.

Verified on 2026-12-23 against a Dynatrace test tenant: logs, spans and metrics encoded by this
library were accepted with no rejected records, and DQL showed them with the expected fields (resource
attributes, severity, trace and span ids on the log, span kind and status, delta counter and gauge). A
platform token sent as `Authorization: Bearer` worked. An independent check with the official OpenTelemetry Collector (v0.167.0, OTLP/HTTP receiver, detailed debug exporter) parsed the same payloads without error: 2 logs with severity numbers and trace ids, 1 span with status Ok, a gauge, and a delta monotonic counter. Not yet verified: sending from inside ODC
(stage 3), and Dynatrace behaviour for large batches or high volume.

The smoke test `DynatraceIngestSmokeTests` repeats this check. It is skipped unless `DT_OTLP_ENDPOINT`
(the `.../api/v2/otlp` base URL) and `DT_TOKEN` (a platform token with the three openpipeline ingest
scopes) are set in the environment. Never commit the token.

## Layout

```
src/DynatraceConnector/    the library (ODC External Logic, .NET 10)
  Interfaces/              [OSInterface] actions exposed to ODC
  Structures/              [OSStructure] types exposed to ODC
  Otlp/                    encoders, trace context, redaction, batching (internal)
  Protos/                  vendored OpenTelemetry .proto files (Apache-2.0, pinned: see Protos/VERSION)
tests/DynatraceConnector.UnitTests/
tools/build_catalog.py     regenerates ../dashboards/catalog.json
```

## Build and test

You need the .NET 10 SDK, or Docker:

```bash
cd odc-connector
docker run --rm -v "$PWD":/work -v nuget-cache:/root/.nuget/packages -w /work \
  mcr.microsoft.com/dotnet/sdk:10.0 dotnet test
```

Package for ODC (framework-dependent, linux-x64), then zip the **contents** of the output folder:

```bash
dotnet publish src/DynatraceConnector/DynatraceConnector.csproj -c Release -r linux-x64 --self-contained false -o publish
(cd publish && zip -r ../DynatraceConnector.zip .)
```

## Dashboard catalog

`dashboards/catalog.json` lists every dashboard with its path and SHA-256. Run
`python3 odc-connector/tools/build_catalog.py` after changing any dashboard and before tagging a
release. `--check` exits non-zero when the catalog is stale.

## Security notes

- The Dynatrace URL and token are never stored in this library or in the repo. Callers pass them per call.
- Attribute values are redacted by default when the key contains `password`, `secret`, `token`,
  `authorization`, `apikey`, `credential`, `cookie` and similar.
