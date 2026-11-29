#!/usr/bin/env bash
# Rebuilds the screenshots and runs the structural UI check (headless, no window).
set -euo pipefail

cd "$(dirname "$0")"

DOTNET="$(scripts/pick-dotnet.sh)"
"$DOTNET" run --project tools/ADBPhoneExplorer.Screenshots -c Debug
python3 tools/verify_screenshots.py docs/screenshots
