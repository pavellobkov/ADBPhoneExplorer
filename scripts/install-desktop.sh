#!/usr/bin/env bash
# Registers ADB Phone Explorer in the applications menu and in the icon theme for the current
# user (no root needed). This also fixes the window/taskbar icon: the desktop environment finds
# the icon by the window class (StartupWMClass=ADBPhoneExplorer).
#
# Usage:
#   ./scripts/install-desktop.sh            # use the Release build (built on demand)
#   ./scripts/install-desktop.sh --debug    # use the Debug build
#   ./scripts/install-desktop.sh --uninstall
set -euo pipefail

cd "$(dirname "$0")/.."
ROOT="$PWD"

DATA_HOME="${XDG_DATA_HOME:-$HOME/.local/share}"
APP_ID="adb-phone-explorer"
DESKTOP_FILE="$DATA_HOME/applications/$APP_ID.desktop"
ICON_DIR="$DATA_HOME/icons/hicolor"

uninstall() {
    rm -f "$DESKTOP_FILE"
    find "$ICON_DIR" -name "$APP_ID.png" -delete 2>/dev/null || true
    gtk-update-icon-cache -q -t -f "$ICON_DIR" 2>/dev/null || true
    update-desktop-database -q "$DATA_HOME/applications" 2>/dev/null || true
    echo "Removed: $DESKTOP_FILE"
}

if [ "${1:-}" = "--uninstall" ]; then
    uninstall
    exit 0
fi

CONFIG="Release"
if [ "${1:-}" = "--debug" ]; then
    CONFIG="Debug"
fi

BINARY="$ROOT/src/ADBPhoneExplorer.App/bin/$CONFIG/net8.0/ADBPhoneExplorer"
if [ ! -x "$BINARY" ]; then
    echo "== building $CONFIG =="
    DOTNET="$(scripts/pick-dotnet.sh)"
    "$DOTNET" build "$ROOT/ADBPhoneExplorer.sln" -c "$CONFIG" -v q -nologo
fi

python3 "$ROOT/tools/make_icons.py" >/dev/null

mkdir -p "$DATA_HOME/applications"
for size in 16 22 24 32 48 64 96 128 256 512; do
    target="$ICON_DIR/${size}x${size}/apps"
    mkdir -p "$target"
    cp "$ROOT/packaging/icons/$APP_ID-$size.png" "$target/$APP_ID.png"
done

sed "s|^Exec=.*|Exec=$BINARY %U|" "$ROOT/packaging/$APP_ID.desktop" > "$DESKTOP_FILE"
chmod 644 "$DESKTOP_FILE"

gtk-update-icon-cache -q -t -f "$ICON_DIR" 2>/dev/null || true
update-desktop-database -q "$DATA_HOME/applications" 2>/dev/null || true

echo "Installed: $DESKTOP_FILE"
echo "Icon:      $ICON_DIR/*/apps/$APP_ID.png"
echo "The application is now in the menu; the taskbar icon is taken from the icon theme."
