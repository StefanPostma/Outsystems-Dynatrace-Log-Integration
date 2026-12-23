# OTEL coverage status

Which OutSystems 11 log types the dashboards in this repo query, and what is still open.
Status as of 2026-12-23. Coverage was read from the dashboard JSON under
`log-streaming/dashboards/`, `logstash/dashboards/` and `shared/dashboards/` (19 files).
It was **not** checked against live OutSystems data.

## Coverage by log type

| Log type | Log streaming | Logstash | Dashboard |
|---|---|---|---|
| Error | full | full | 1.0 Top findings, 2.0 Error Trends, 2.1 Error Raw Data, 2.2 Error Deep Dive |
| General | partial | partial | 1.0 Top findings (only the `SLOWSQL` tag) |
| Screen | full | full | 5.0 Screen Session Health |
| MobileRequest | full | full | 7.0 Mobile Requests |
| Integration | partial | partial | 3.0 Integrations, via the derived `outsystems.api.*` fields |
| ServiceAPI | partial | partial | 3.0 Integrations, via the derived `outsystems.api.*` fields |
| Extension | partial | partial | 6.0 Extensions and Timers |
| CyclicJob | partial | partial | 6.0 Extensions and Timers |
| RequestEvent | partial | partial | 4.0 Request performance (total, query, integration, extension and session-acquisition time for `WebScreenServerExecuted`) |
| WebReference | n/a | partial | 3.0 Integrations (Logstash only) |
| BPT Process | n/a | full | 3.0 Processes (Logstash only) |

Every documented log type now has at least one dashboard.

## Open work

1. **SLOs and Site Reliability Guardians** on `outsystems.request.duration`. Not started: it needs
   deployed dashboards and live data to pick thresholds.
2. **Correlate RUM with backend RequestEvent.** See `RUM-Log-Correlation.md`. Not started: it needs
   live RUM and OutSystems data in the same tenant.
3. **Live verification.** The new `4.0 Request performance` and `7.0 Mobile Requests` queries pass
   `dtctl verify` (syntax only) and have not run against OutSystems data. The stacked bar setting
   (`groupMode`) has not been checked in the dashboard UI.

## Items to verify against a live stream

- `outsystems.api.response_time` may mix units. The OutSystems docs list ServiceAPI and
  MobileRequest durations in seconds and Integration durations in milliseconds.
- `outsystems.api.direction` is set to "consumed" for every record, although
  `outsystems.integration.type` distinguishes consumed from exposed.
- The field mapping does not yet list the `IntDetailLog`, `MRDetailLog` and `ServiceAPIDetailLog`
  types, or the RequestEvent fields `ec`, `tcie`, `tee`, `tet` and `tqe`.

## OutSystems platform changes worth knowing

- 2026-08-05: the `Detail` field on the three detail logs moved to `log.body`.
- Platform Server 11.42.0 (2026-06-29): client-cancelled REST requests are no longer logged as
  errors or integrations, so error trends step down after an upgrade.

Source: the OutSystems 11 documentation, "Logged data fields".

## Dashboard fixes applied

`shared/dashboards/4.0 RUM Overview.json`:

- The `AppName` variable query had `summarize by:` with no aggregation, which blocked every tile. It
  now aggregates and returns a single column.
- `$TimeShift`, `$KPI` and `$ApdexThreshold` now use `:noquote`, so they are not quoted into
  durations and field names.
- The `lcp.value` field returned no data. The KPI list now uses
  `web_vitals.largest_contentful_paint`.

The variable query and all 12 tile queries pass `dtctl verify` (syntax only). The dashboard has not
been redeployed or tested against a live tenant.

## Suggested visualisation improvements

- `4.0 Request performance`: break the time split down per screen. It is per application today,
  because the RequestEvent screen field is not confirmed in the field mapping.
- `3.0 Integrations`: derive direction from `outsystems.integration.type`, add variables, a top list
  and a p95 line chart.
- `1.0 Top findings`: rebuild the three pie tiles on logs. They depend on bizevents that only the demo
  generator produces.
- `5.0` and `6.0`: use colour rules instead of emoji classes, and chart timer drift over time.
- `2.2 Error Deep Dive`: make it a single-request view keyed on `outsystems.request.key`.
