#!/usr/bin/env bash
# Runs the ADB Phone Explorer application.
set -euo pipefail

cd "$(dirname "$0")"

DOTNET="$(scripts/pick-dotnet.sh)"
APP="src/ADBPhoneExplorer.App/bin/Release/net8.0/ADBPhoneExplorer.dll"

# The application targets .NET 8, but thanks to RollForward=LatestMajor it
# also runs on .NET 9/10 when no 8th runtime is installed.
if [ ! -f "$APP" ]; then
  echo "Build not found — building (./build.sh)…"
  ./build.sh
fi

if [ "${1:-}" = "--framework-info" ]; then
  echo "dotnet: $DOTNET"
  "$DOTNET" --list-runtimes | grep 'Microsoft.NETCore.App' || true
  ls "$(dirname "$APP")/ADBPhoneExplorer.runtimeconfig.json" && cat "$(dirname "$APP")/ADBPhoneExplorer.runtimeconfig.json"
  exit 0
fi

exec "$DOTNET" "$APP" "$@"
