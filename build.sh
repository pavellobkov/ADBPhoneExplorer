#!/usr/bin/env bash
# Builds ADB Phone Explorer and runs the test suite.
set -euo pipefail

cd "$(dirname "$0")"

DOTNET="$(scripts/pick-dotnet.sh)"
echo "== dotnet: $DOTNET =="
"$DOTNET" --version

echo "== restore =="
"$DOTNET" restore ADBPhoneExplorer.sln -v q

echo "== build (Release) =="
"$DOTNET" build ADBPhoneExplorer.sln -c Release --no-restore -v q

echo "== version consistency =="
python3 tools/check_versions.py

echo "== tests =="
"$DOTNET" test tests/ADBPhoneExplorer.Core.Tests -c Release --no-build -v q

# ./build.sh --package also builds the installation packages (see ./package.sh).
if [ "${1:-}" = "--package" ]; then
    echo "== packages =="
    ./package.sh
fi

echo "== done: src/ADBPhoneExplorer.App/bin/Release/net8.0/ADBPhoneExplorer =="
