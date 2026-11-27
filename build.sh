#!/usr/bin/env bash
# Сборка ADB Phone Explorer и запуск автотестов.
set -euo pipefail

cd "$(dirname "$0")"

DOTNET="$(scripts/pick-dotnet.sh)"
echo "== dotnet: $DOTNET =="
"$DOTNET" --version

echo "== restore =="
"$DOTNET" restore ADBPhoneExplorer.sln -v q

echo "== build (Release) =="
"$DOTNET" build ADBPhoneExplorer.sln -c Release --no-restore -v q

echo "== tests =="
"$DOTNET" test tests/ADBPhoneExplorer.Core.Tests -c Release --no-build -v q

echo "== готово: src/ADBPhoneExplorer.App/bin/Release/net8.0/ADBPhoneExplorer =="
