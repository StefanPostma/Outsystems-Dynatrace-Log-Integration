# Limitations

- **Beta.** ODC external logic is a Beta Feature of OutSystems and can change or be discontinued. Terms: https://www.outsystems.com/legal/beta-features-agreement
- **No automatic platform telemetry.** The connector only sends what your app passes to it. Platform logs, traces and metrics shown in ODC Portal are not reachable from external logic. Instrumentation is manual: wrap your actions and REST calls and call `SendLogs`, `SendSpans`, `SendMetrics` yourself.
- **ODC's native App Analytics Stream** is a separate, paid OutSystems add-on that exports platform telemetry. This connector does not replace it, and does not need it.
- **Stateless.** Each call is one batch. There is no background buffer, so telemetry that is not sent in the call is lost. Spans are sent finished, not started and ended.
- **Limits.** 5.5 MB per call (inputs plus outputs), 95 seconds per call, 1 GB memory, no async. Large lists are split into several requests, but one call must still finish in time.
- **Network.** The ODC runtime must be able to reach your Dynatrace host over HTTPS. Environments behind restrictive egress rules may need a network exception.
- **Dashboards use OutSystems 11 field names for now.** The catalog ships the dashboards of the OutSystems 11 tracks (log streaming and Logstash). They will show data only for OutSystems 11 sources, not for data sent by this connector. ODC dashboards will follow once the ODC field set is confirmed.
- **Dashboard import needs outbound HTTPS to GitHub** (public repository, no GitHub token) and a Dynatrace token with document scopes. "Latest" means the newest release tag, not the main branch, unless you choose a branch.
- **Not verified at scale.** Behaviour for very large batches or high volume has not been tested.
- **Not an official OutSystems or Dynatrace product.**
