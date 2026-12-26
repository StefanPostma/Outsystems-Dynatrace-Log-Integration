# Library for the Forge listing: DynatraceObservability

A ready-made ODC library on top of the DynatraceConnector. Apps call one action per operation
instead of writing their own logging, tracing and metrics code. It is published as a separate Forge
asset (type: Library), after the connector and before the example app.

## Listing text

**Name:** Dynatrace Observability (internal name `DynatraceObservability`)

**Short description (under 200 characters):** Ready-made actions and a browser-monitoring block that send logs, traces, metrics and RUM data to Dynatrace. Configure it once per stage, then call one action.

**Detailed description:**
Use Dynatrace from your own ODC app without writing the telemetry code yourself. The library wraps
the DynatraceConnector, so you do not call the connector's individual actions.

- **TrackOperation:** reports one log, one span and a set of metrics for an operation in a single call. Pass the service name, the operation name, a result and a duration.
- **GetSettingsStatus:** tells you whether the endpoint and token are set. It never returns their values.
- **GetMonitoringConfig:** returns the browser-monitoring script URL, whether it is enabled and the deployment environment.
- **TestDynatraceConnection:** sends a small test to logs, traces and metrics and reports the HTTP status and a clear message.
- **DynatraceRum block:** put it in your layout to load the Dynatrace browser-monitoring script once per page, with an optional script URL override.

**Settings (set once per stage in ODC Portal, Configuration):** OtlpEndpoint, IngestToken (secret),
RumScriptUrl, DeploymentEnvironment, and the switches EnableLogs, EnableTraces, EnableMetrics and
EnableRum. All defaults are empty or safe. Nothing is sent until you set the endpoint and token.

Requires the DynatraceConnector and a Dynatrace environment. Beta Feature. Published by Vinceste IT,
licence GPL-3.0. See the DynatraceConnector listing for the Dynatrace token scopes.

## What a user does after installing
1. Install the DynatraceConnector first, then this library, and add the library as a dependency of your app.
2. In ODC Portal open the library, then Configuration, and set the OTLP base URL (`.live.` domain, ending in `/api/v2/otlp`) and the ingest token for each stage. Optional: the RUM script URL (ends in `_complete.js`).
3. Call `TestDynatraceConnection` from a screen. It must report success.
4. Call `TrackOperation` at the end of your server actions, and drop the `DynatraceRum` block in your layout.
5. Import the ODC dashboards (see the DynatraceConnector listing) and pick your service name.

## Before submitting (checklist)
- [x] Released as version tag `0.1.1` (has the icon).
- [x] Description set; icon set (three bars on navy).
- [ ] Settings defaults are empty: no endpoint, token or RUM URL (checked earlier, re-check in ODC Portal, Configuration).
- [ ] No tenant names, emails or ids in descriptions, action texts or settings.
- [ ] The DynatraceConnector is on Forge first: the wizard checks that dependencies can be installed.
- [ ] Screenshot: the action list in ODC Studio (no tenant name) and the Diagnostics screen of the example app.
- [ ] Licence and publisher texts match the connector listing.
