# Limitations

- **Beta.** ODC external logic is a Beta Feature of OutSystems and can change or be discontinued. Terms: https://www.outsystems.com/legal/beta-features-agreement
- **Not zero-code.** There is no OneAgent-style automatic instrumentation on ODC. What you get depends on what you add:

  | Signal | Needs a change in each app? | How |
  |---|---|---|
  | Browser monitoring (RUM): page views, route changes, JavaScript errors, the browser's calls to the server | One small change per app | Load the Dynatrace script tag on every page, for example from the layout. Everything after that is automatic. |
  | Server logs, spans, metrics | Yes, for every action you want to see | Call `SendLogs`, `SendSpans`, `SendMetrics` from your actions (a shared wrapper action keeps this to one call). Nothing is captured automatically. |
  | Platform logs, traces, metrics with no app changes | No | ODC's own App Analytics Stream (see below). |

- **ODC's native App Analytics Stream** is a separate add-on subscription from OutSystems that streams platform telemetry as OTLP, with Dynatrace as a supported destination. It needs the add-on and the "manage analytics stream" permission in ODC Portal. This connector neither replaces nor requires it; where you have it, it covers the code-free server side and this connector adds custom, business-level telemetry on top.
- **Browser and server traces are not linked automatically.** ODC server actions cannot read the incoming `traceparent` header and there is no OneAgent, so the browser's trace id differs from the server's. Join them by route and time (the action name in the browser call matches the span name) or share an explicit correlation id. The route-and-time join is approximate. See `tests/e2e/RUM-TRACE-CORRELATION.md` in the repository.
- **Settings are per app.** The endpoint and token are entered in each consuming app's configuration in ODC Portal. ODC Connections do not offer a generic REST connection, so there is no single place to enter them for every app yet.
- **Timestamps have whole-second resolution** in ODC. Span start and end times therefore round to the second, so short spans can show a duration of 0. Measure durations yourself (for example with a database clock) and send them as a metric or attribute.
- **Stateless.** Each call is one batch. There is no background buffer, so telemetry that is not sent in the call is lost. Spans are sent finished, not started and ended.
- **Limits.** 5.5 MB per call (inputs plus outputs), 95 seconds per call, 1 GB memory, no async. Large lists are split into several requests, but one call must still finish in time.
- **Network.** The ODC runtime must be able to reach your Dynatrace host over HTTPS. Environments behind restrictive egress rules may need a network exception.
- **Two kinds of dashboards in the catalog.** The `odc` track (seven dashboards, 1.0 to 3.1) is built for the data this connector sends. The OutSystems 11 tracks (log streaming and Logstash) use OutSystems 11 field names and show data only for OutSystems 11 sources. Browser and server data in the ODC frontend dashboards are matched by action name and time, see above.
- **Dashboard import needs outbound HTTPS to GitHub** (public repository, no GitHub token) and a Dynatrace token with document scopes. "Latest" means the newest release tag, not the main branch, unless you choose a branch.
- **Not verified at scale.** Behaviour for very large batches or high volume has not been tested.
- **Not an official OutSystems or Dynatrace product.**
