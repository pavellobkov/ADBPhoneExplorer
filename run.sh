#!/usr/bin/env bash
# Запуск приложения ADB Phone Explorer.
set -euo pipefail

cd "$(dirname "$0")"

DOTNET="$(scripts/pick-dotnet.sh)"
APP="src/ADBPhoneExplorer.App/bin/Release/net8.0/ADBPhoneExplorer.dll"

# Приложение собирается под .NET 8, но благодаря RollForward=LatestMajor
# запускается и на .NET 9/10, если 8-го рантайма в системе нет.
if [ ! -f "$APP" ]; then
  echo "Сборка не найдена — собираю (./build.sh)…"
  ./build.sh
fi

if [ "${1:-}" = "--framework-info" ]; then
  echo "dotnet: $DOTNET"
  "$DOTNET" --list-runtimes | grep 'Microsoft.NETCore.App' || true
  ls "$(dirname "$APP")/ADBPhoneExplorer.runtimeconfig.json" && cat "$(dirname "$APP")/ADBPhoneExplorer.runtimeconfig.json"
  exit 0
fi

exec "$DOTNET" "$APP" "$@"
