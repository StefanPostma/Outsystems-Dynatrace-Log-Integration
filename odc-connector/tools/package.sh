#!/usr/bin/env bash
# Builds the ODC upload package in the .NET 10 SDK image (no local dotnet needed).
# Output: odc-connector/dist/DynatraceConnector.zip (contents of the publish folder at the zip root).
set -euo pipefail
cd "$(dirname "$0")/.."
ROOT="$PWD"
IMAGE="${DOTNET_SDK_IMAGE:-mcr.microsoft.com/dotnet/sdk:10.0}"
PUBLISH="dist/publish"
ZIP="dist/DynatraceConnector.zip"
MAX_BYTES=$((30 * 1024 * 1024))   # ODC cap is ~50 MB (base64 ~67 MB); stay far below

rm -rf dist && mkdir -p dist

docker run --rm -v "$ROOT":/work -v nuget-cache:/root/.nuget/packages -w /work "$IMAGE" \
  dotnet publish src/DynatraceConnector/DynatraceConnector.csproj \
    -c Release -r linux-x64 --self-contained false -o "$PUBLISH"

# The container runs as root; make the output ours so zip and cleanup work.
docker run --rm -v "$ROOT":/work -w /work "$IMAGE" chown -R "$(id -u):$(id -g)" dist

# Zip the CONTENTS, not the folder. Exclude debug symbols and any stray test or SDK files.
(cd "$PUBLISH" && zip -X -r "../DynatraceConnector.zip" . -x '*.pdb')

echo "--- zip contents ---"
unzip -l "$ZIP"
SIZE=$(wc -c < "$ZIP" | tr -d ' ')
echo "--- size: $SIZE bytes ($((SIZE / 1024)) KB) ---"

LIST=$(unzip -Z1 "$ZIP")
fail=0
echo "$LIST" | grep -qx 'DynatraceConnector.dll'       || { echo "FAIL: DynatraceConnector.dll not at zip root"; fail=1; }
echo "$LIST" | grep -qx 'DynatraceConnector.deps.json' || { echo "FAIL: DynatraceConnector.deps.json not at zip root"; fail=1; }
echo "$LIST" | grep -qx 'Google.Protobuf.dll'          || { echo "FAIL: Google.Protobuf.dll not at zip root"; fail=1; }
echo "$LIST" | grep -qx 'OutSystems.ExternalLibraries.SDK.dll' || { echo "FAIL: OutSystems.ExternalLibraries.SDK.dll not at zip root"; fail=1; }
echo "$LIST" | grep -q '^dist/\|^publish/' && { echo "FAIL: zip contains a wrapping folder"; fail=1; }
[ "$SIZE" -lt "$MAX_BYTES" ] || { echo "FAIL: zip larger than $MAX_BYTES bytes"; fail=1; }
[ "$fail" -eq 0 ] && echo "OK: package looks valid" || exit 1
