#!/usr/bin/env bash
# Пересборка скриншотов и структурная проверка интерфейса (headless, без окна).
set -euo pipefail

cd "$(dirname "$0")"

DOTNET="$(scripts/pick-dotnet.sh)"
"$DOTNET" run --project tools/ADBPhoneExplorer.Screenshots -c Debug
python3 tools/verify_screenshots.py docs/screenshots
