#!/bin/sh
# Launcher used by the Linux packages: starts the published application with its own libraries.
set -e
APP_DIR="${ADBPE_HOME:-/usr/lib/adb-phone-explorer}"
exec "$APP_DIR/ADBPhoneExplorer" "$@"
