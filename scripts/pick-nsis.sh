#!/usr/bin/env bash
# Finds (or provisions) makensis — the NSIS compiler that builds the Windows installer .exe.
#
# NSIS runs natively on Linux; the packages "nsis" and "nsis-common" are enough. Root is not
# required: when makensis is not installed system-wide, the .deb files are downloaded and
# unpacked into ~/.local/opt/nsis.
#
# Prints "makensis<TAB>NSISDIR" on success; exits with 1 when NSIS cannot be found.
set -euo pipefail

LOCAL_ROOT="${ADBPE_NSIS_DIR:-$HOME/.local/opt/nsis}"

if command -v makensis >/dev/null 2>&1; then
    dir="${NSISDIR:-/usr/share/nsis}"
    if [ -d "$dir/Stubs" ]; then
        printf '%s\t%s\n' "$(command -v makensis)" "$dir"
        exit 0
    fi
fi

if [ -d "$LOCAL_ROOT/usr/share/nsis/Stubs" ] && [ -x "$LOCAL_ROOT/usr/bin/makensis" ]; then
    printf '%s\t%s\n' "$LOCAL_ROOT/usr/bin/makensis" "$LOCAL_ROOT/usr/share/nsis"
    exit 0
fi

# Provision a private copy from the distribution packages (no root needed).
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT

if ! command -v apt-get >/dev/null 2>&1; then
    echo "!! makensis not found and apt-get is not available" >&2
    exit 1
fi

echo "== installing a private NSIS copy into $LOCAL_ROOT ==" >&2
( cd "$work" && apt-get download nsis nsis-common >/dev/null 2>&1 ) || {
    echo "!! could not download the nsis packages" >&2
    exit 1
}

mkdir -p "$LOCAL_ROOT"
for deb in "$work"/nsis_*.deb "$work"/nsis-common_*.deb; do
    dpkg -x "$deb" "$LOCAL_ROOT"
done

if [ ! -x "$LOCAL_ROOT/usr/bin/makensis" ] || [ ! -d "$LOCAL_ROOT/usr/share/nsis/Stubs" ]; then
    echo "!! the nsis packages were unpacked but look incomplete" >&2
    exit 1
fi

printf '%s\t%s\n' "$LOCAL_ROOT/usr/bin/makensis" "$LOCAL_ROOT/usr/share/nsis"
