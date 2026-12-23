# Release notes

## 0.1.0 (first release, not yet published)

- `SendLogs`, `SendSpans`, `SendMetrics`: OTLP protobuf over HTTP to Dynatrace, chunking under the 5.5 MB limit, retry on 429 and 5xx, redaction of sensitive attribute values by default.
- `TestConnection`: checks the endpoint and token without sending data.
- `NewTraceContext`, `ParseTraceparent`: W3C trace context helpers.
- `ListDashboardCatalog`, `PreviewDashboard`, `ImportDashboard`: import Dynatrace dashboards from the project repository with checksum verification.
- Beta Feature (ODC external logic). Dashboards use OutSystems 11 field names.
