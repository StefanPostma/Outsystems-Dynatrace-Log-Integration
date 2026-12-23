# End-to-end validation: telemetry, RUM sessions and trace correlation

Purpose: prove, on a real ODC app, that (1) logs, spans and metrics arrive in Dynatrace,
(2) browser RUM sessions arrive for the same app, and (3) a browser action and the
server-side telemetry it triggers can be tied together by one trace id.

Use a demo app that follows the pattern below (Accounts, Transfer, Transactions, Chaos,
Diagnostics screens). Replace the placeholders in the queries; keep real hostnames, ids and
tokens out of this repository.

Placeholders: `<SERVICE>` = the app's service name setting, `<FRONTEND>` = the Dynatrace
frontend name (`frontend.name`), `<RUN>` = the run id or trace id you want to inspect.

## 0. Preconditions
- App published; endpoint, token and RUM script URL configured in ODC Portal (only the URL ending in `_complete.js`, not the full inline script tag).
- Dynatrace: an agentless Web frontend exists and RUM is enabled.
- Open the app in a normal browser window with no tracker blocking.
- Diagnostics screen: "Test connection" = success, RUM "dtrum present" = yes.

## 1. Scenario script (about 5 minutes)
1. Accounts: Seed demo data.
2. Transfer: normal transfer (note the displayed "RUM trace id used").
3. Transfer: amount 666 (slow path, about 3 s).
4. Transfer: repeat a normal transfer 10 times (about 1 in 10 fails by design).
5. Chaos: Trigger error, Slow action, Log burst, Client error.
6. Navigate between screens (single-page route changes).
7. Wait 2 minutes, then run the queries.

## 2. Server-side signals

Logs:
```
fetch logs, from:now()-1h
| filter service.name == "<SERVICE>"
| summarize n=count(), by:{loglevel}
```
Spans:
```
fetch spans, from:now()-1h
| filter service.name == "<SERVICE>"
| summarize n=count(), p50=percentile(duration, 50), by:{span.name}
```
Metrics:
```
timeseries n=sum(odc.operation.count), by:{operation.name, outcome}, from:now()-1h
```
Pass: all three return rows; failures appear with `outcome = failure` and error logs.

## 3. RUM sessions
First check (adjust fields if a sample record shows different names):
```
fetch user.events, from:now()-1h
| filter frontend.name == "<FRONTEND>"
| summarize events=count(), sessions=countDistinct(dt.rum.session.id)
```
JavaScript error from the Chaos "Client error" button:
```
fetch user.events, from:now()-1h
| filter frontend.name == "<FRONTEND>" and characteristics.has_error == true
| fields timestamp, error.display_name, page.url.path
```
Pass: sessions > 0, page views per screen, one JavaScript error after the Chaos click.

## 4. Trace correlation (the core test)
The Transfer screen reads the RUM trace id in the browser and passes it to the server
action, which then uses it as the trace id of its log, span and metrics.

Take the id shown as "RUM trace id used" on the Transfer screen, then:
```
fetch spans, from:now()-1h | filter trace.id == "<RUN>"
```
```
fetch logs, from:now()-1h | filter trace_id == "<RUN>"
```
```
fetch user.events, from:now()-1h | filter trace.id == "<RUN>"
```
Overall linkage rate, server spans whose trace id also exists in RUM:
```
fetch spans, from:now()-1h
| filter service.name == "<SERVICE>" and span.name == "TransferFunds"
| summarize spans=count(), distinctTraces=countDistinct(trace.id)
```
Pass: the same trace id returns rows in at least two of the three sources (server spans
and logs, plus a RUM request event when the browser exposes it).

Expected limits (record what you actually see):
- Without OneAgent on the backend, Dynatrace does not link frontend and backend
  automatically; linkage here relies on passing the id explicitly.
- If the browser API returns no trace id, the server generates one; the screen shows an
  empty "RUM trace id used" and the test is then a server-only pass.
- Span times have whole-second resolution on the ODC date type; duration comes from the
  `odc.operation.duration_ms` metric and the stored `DurationMs`.

## 4b. Linking browser calls to server spans by route and time (works without app changes)
ODC server actions cannot read the incoming `traceparent` header, so the browser trace id and
the server trace id differ. Dynatrace's browser script records every call the page makes
(`user.events` with `characteristics.has_request`, `http.request.method`, `url.path`, `trace.id`).
The last path segment of a server action call is `Action<Name>`, and the server span is named
`<Name>`, so the two can be joined on the action name plus a short time window.

```
fetch user.events, from:now()-2h
| filter frontend.name == "<FRONTEND>" and characteristics.has_request == true and http.request.method == "POST"
| filter contains(url.path, "/Action")
| fieldsAdd action = substring(arrayLast(splitString(url.path, "/")), from:6)
| fields rum_time = start_time, action, rum_trace = trace.id
| join [
    fetch spans, from:now()-2h
    | filter service.name == "<SERVICE>"
    | fields srv_time = start_time, action = span.name, srv_trace = trace.id, srv_span = span.id, failed = request.is_failed
  ], kind:inner, on:{action}, fields:{srv_time, srv_trace, srv_span, failed}
| fieldsAdd gap_s = abs(toDouble(rum_time - srv_time)) / 1000000000
| filter gap_s <= 3
| sort rum_time asc
| fields rum_time, action, gap_s, rum_trace, srv_trace, srv_span, failed
```
Pass: every server span you triggered appears once, with a small gap (first run: 0.35 to 0.84 s).
Limit: the join is approximate. Two users calling the same action within the window can be
paired wrongly, and server span times have whole-second resolution. Narrow the window or add a
session filter when testing with several people. An exact link needs a shared correlation id.

First-run notes (field names verified): `user.events` uses `start_time` (not `timestamp`),
`trace.id` and `span.id`; spans use `start_time`, `trace.id`, `span.id`; logs use `trace_id`,
`span_id`. Do not use `replaceString(..., "Action", "")`: it also strips "Action" inside
`ChaosSlowAction`.

## 5. Result record
| Check | Expected | Result |
|---|---|---|
| Test connection | success | |
| Logs / spans / metrics arrive | yes | |
| RUM sessions arrive | yes | |
| JS error captured | yes | |
| Same trace id in spans + logs | yes | |
| Same trace id in RUM events | best effort | |
| Random failure (SQL) fires about 1 in 10 | yes | |
| Slow path (SQL sleep) about 3 s | yes | |

Section 4b field names were verified on a first real run; sections 3 and 4 still use the
docs' names and should be adjusted after the next run (for example `timestamp` is
`start_time` on `user.events`).
