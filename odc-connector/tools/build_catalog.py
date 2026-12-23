#!/usr/bin/env python3
"""Builds dashboards/catalog.json: the list of importable Dynatrace dashboards.

The Dynatrace Console app reads this file from a release tag of this repository and verifies each
dashboard against its sha256 before import. Run this after any change to a dashboard JSON file, and
before tagging a release:

    python3 odc-connector/tools/build_catalog.py          # rewrite the catalog
    python3 odc-connector/tools/build_catalog.py --check  # exit 1 if the catalog is stale (for CI)
"""
import hashlib
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
CATALOG = ROOT / "dashboards" / "catalog.json"
REPOSITORY = "StefanPostma/Outsystems-Dynatrace-Log-Integration"

# (directory, track, platform). The "odc" track reads the OTLP data the ODC connector sends. Dashboards in "shared" that do not read OutSystems log fields are platform "any".
TRACKS = [
    ("log-streaming/dashboards", "log-streaming", "outsystems11"),
    ("logstash/dashboards", "logstash", "outsystems11"),
    ("shared/dashboards", "shared", "outsystems11"),
    ("odc/dashboards", "odc", "odc"),
]
PLATFORM_OVERRIDES = {"shared/dashboards/4.0 RUM Overview.json": "any"}


def entry(directory: str, track: str, platform: str, path: Path) -> dict:
    rel = path.relative_to(ROOT).as_posix()
    data = path.read_bytes()
    doc = json.loads(data)
    slug = re.sub(r"[^a-z0-9]+", "-", f"{track}-{path.stem}".lower()).strip("-")
    return {
        "id": slug,
        "name": path.stem,
        "track": track,
        "platform": PLATFORM_OVERRIDES.get(rel, platform),
        "path": rel,
        "sha256": hashlib.sha256(data).hexdigest(),
        "tiles": len(doc.get("tiles", {})),
        "variables": [v.get("key") for v in doc.get("variables", [])],
    }


def build() -> dict:
    dashboards = []
    for directory, track, platform in TRACKS:
        for path in sorted((ROOT / directory).glob("*.json")):
            dashboards.append(entry(directory, track, platform, path))
    return {"schemaVersion": 1, "repository": REPOSITORY, "dashboards": dashboards}


def main() -> int:
    text = json.dumps(build(), indent=2, ensure_ascii=False) + "\n"
    if "--check" in sys.argv:
        if not CATALOG.exists() or CATALOG.read_text() != text:
            print("dashboards/catalog.json is stale: run odc-connector/tools/build_catalog.py", file=sys.stderr)
            return 1
        print("catalog is up to date")
        return 0
    CATALOG.parent.mkdir(exist_ok=True)
    CATALOG.write_text(text)
    print(f"wrote {CATALOG.relative_to(ROOT)} with {len(build()['dashboards'])} dashboards")
    return 0


if __name__ == "__main__":
    sys.exit(main())
