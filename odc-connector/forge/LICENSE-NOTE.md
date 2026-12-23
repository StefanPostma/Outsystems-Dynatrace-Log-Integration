# Licence

The connector is licensed under the **GNU General Public License v3.0** (GPL-3.0), the same licence as the rest of this repository. The full text is in `LICENSE` in this folder (a copy of the repository root `LICENSE`). The repository owner decided this.

Notes for the Forge listing and for users:
- GPL-3.0 applies to the connector library. Apps that call its server actions through ODC are separate works that do not link the library's code themselves; if you redistribute the library or a modified version, the GPL terms apply to that distribution.
- Vendored OpenTelemetry `.proto` files are Apache-2.0 (see `src/DynatraceConnector/Protos/LICENSE`). Keep that notice with the package.
- NuGet dependencies keep their own licences: `Google.Protobuf` (BSD-3-Clause) and `OutSystems.ExternalLibraries.SDK` (see its terms on NuGet).
- Publisher: Vinceste IT, https://vinceste.nl.
