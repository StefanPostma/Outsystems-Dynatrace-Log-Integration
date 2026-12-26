# Example app for the Forge listing: OdcObservabilityLab

A small banking-style app that shows every part of the DynatraceConnector working together.
It is published as a separate Forge asset (type: Reactive web app) after the connector and the DynatraceObservability library. It calls the library, not the connector directly.

## Listing text

**Name:** Dynatrace Connector Example (internal name `OdcObservabilityLab`)

**Short description (under 200 characters):** Banking demo that sends logs, traces, metrics and browser data to Dynatrace with the DynatraceConnector, with a deliberate error, slow action and log burst to try.

**Detailed description:**
Shows how to use the DynatraceConnector in a real app. Each operation reports one log, one span and
a set of metrics through a single wrapper action, `TrackOperation`, so your screens stay simple.

- **Accounts, Transfer, Transactions:** a small banking flow with validation and a simulated failure path.
- **Chaos:** buttons that create a deliberate error, a slow action (about 3 seconds) and a burst of logs, so there is data to look at.
- **Diagnostics:** tells you whether the endpoint and token are set (never shows them) and runs the connection test.
- **Dashboards:** lists the dashboards in the catalog, previews their queries and imports them into Dynatrace.
- **Browser monitoring:** a block that loads the Dynatrace RUM script once per page.

Requires the DynatraceObservability library (which uses the DynatraceConnector) and a Dynatrace environment. Beta Feature. Published by
Vinceste IT, licence GPL-3.0.

## What a user does after installing
1. Open the app in ODC Portal, then Configuration, and open the DynatraceObservability library and set its settings (once per stage): the OTLP base URL (`.live.` domain, ending in `/api/v2/otlp`) and the ingest token. Optional: the RUM script URL (ends in `_complete.js`).
2. Open the app, go to Diagnostics and run the connection test. It must say success.
3. Click "Seed demo data" on Accounts, then use Transfer and Chaos to generate data.
4. Import the seven ODC dashboards from the Dashboards screen (or with `ImportDashboard` from your own app).
5. In Dynatrace open 1.0 Service Overview and pick the service `odc-observability-lab`.

## Before submitting (checklist)
- [ ] Settings defaults are empty: no endpoint, no token, no RUM URL. They now live in the DynatraceObservability library; the app only keeps `ServiceName` (`odc-observability-lab`).
- [ ] No tenant names, emails or ids in screens, texts, descriptions or test data. Seed accounts are fictional (`NL01DEMO0001` to `0005`).
- [x] Dashboards screen published (with tooltips, token scopes and screenshot preview).
- [x] App description set and icon added.
- [x] Released as version tag `0.1.1` (uses library 0.1.1; Log burst is 20 items to stay under the 10 s limit).
- [ ] Submit with the ODC Portal wizard "Submit to Forge".
- [ ] The DynatraceConnector and the DynatraceObservability library must be on Forge first: the wizard checks that dependencies can be installed.
- [ ] Screenshots: Accounts, Chaos, Diagnostics, Dashboards (without URLs or account names).
- [ ] Licence and publisher texts match the connector listing.
