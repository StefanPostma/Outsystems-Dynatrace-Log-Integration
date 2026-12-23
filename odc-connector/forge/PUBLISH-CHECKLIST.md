# Forge publish checklist (preparation only, nothing submitted)

Status legend: [x] done, [ ] open, (owner) = needs a decision or action from the repository owner.

## Package
- [x] Zip builds with `tools/package.sh` (library, protobuf, SDK, deps file at the zip root).
- [x] 175 unit and contract tests pass; live ingest smoke tests pass against a Dynatrace tenant.
- [x] Listing texts drafted: `summary.md`, `documentation.md`, `limitations.md`, `release-notes.md`.
- [ ] Rebuild the zip from the final commit and record its SHA-256 in the release notes.

## Blocking before submission
- [x] Publisher: Vinceste IT, https://vinceste.nl; source link is the repository folder `odc-connector/` (set in the listing texts).
- [x] Licence: GPL-3.0 (owner decision); `LICENSE` added in `odc-connector/`, see `LICENSE-NOTE.md`.
- [ ] End-to-end validation on a real ODC app passed, see `../tests/e2e/RUM-TRACE-CORRELATION.md`.
      Record the outcome in `limitations.md` (what is verified, what is best effort).
- [ ] Live test of `ImportDashboard` against the Dynatrace Document API with a token that has
      `document:documents:read` and `document:documents:write`; the catalog must be reachable on the
      default branch or a release tag (the `latest` option fails without a release tag, by design).
- [ ] Regenerate the dashboard catalog (`tools/build_catalog.py`) after any dashboard change;
      `--check` must pass in CI.

## Known follow-ups (decide: fix first or list as limitations)
- [ ] Endpoint validation: reject trailing dots and stray characters with a clear message;
      404 hint should name the `dynatracelabs.com` domain for sprint tenants.
- [ ] Timestamps: ODC dates have whole-second resolution. Consider optional Unix-millisecond inputs
      on `SendLogs` and `SendSpans` so spans can carry real durations (the date fields stay as fallback).
- [ ] Optional: a second action set that returns encoded OTLP bytes only, if a shared credential
      store becomes available in ODC (Connections do not cover this today).
- [ ] Settings are per app or per library consumer; a single shared setting across apps is not
      solved yet. State this plainly in `limitations.md`.

## Release steps (after the blockers are closed)
1. Final run of `dotnet test` and `tools/build_catalog.py --check`.
2. Run the publish guard scan on the diff (no tenant hostnames, ids, tokens, emails, personal names).
3. Commit on `feat/odc-connector`, push, open a pull request, merge when reviewed (owner).
4. Upload the final zip to the tenant, publish the external library, release it with a version tag
   (suggested `0.1.0`); each step is a separate confirmation.
5. Submit to Forge with an icon, the texts above and screenshots of the demo app (owner).
   Support contact and publisher name are the owner's to choose; keep them out of this repository.

## Demo app for the listing (optional)
The demo app built for validation (accounts, transfer, transactions, chaos, diagnostics, RUM block)
lives only in the ODC tenant. If it should ship with the listing, export it from ODC Studio
(owner) and strip all settings values first; defaults must stay empty.
