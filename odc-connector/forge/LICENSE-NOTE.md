# Licence: decision needed from the repository owner

No licence has been chosen for the connector. This file is a placeholder; do not publish to Forge until the owner decides.

Facts to weigh:
- The repository root currently carries the **GNU GPL v3** (`/LICENSE`). A Forge component is distributed as a compiled library that apps link against, which GPL-3.0 can make awkward for consumers. Decide whether `odc-connector/` gets its own licence.
- Vendored OpenTelemetry `.proto` files are Apache-2.0 (see `src/DynatraceConnector/Protos/LICENSE`). Keep that notice with the package.
- NuGet dependencies: `Google.Protobuf` (BSD-3-Clause) and `OutSystems.ExternalLibraries.SDK` (check its licence terms on NuGet).
- Forge asks for a licence or terms statement on submission.

Owner action: choose the licence, add a `LICENSE` file to `odc-connector/`, and update this note.
