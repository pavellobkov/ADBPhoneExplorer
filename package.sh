#!/usr/bin/env bash
# Builds the installation packages of ADB Phone Explorer:
#
#   dist/adb-phone-explorer_<version>_amd64.deb            Debian/Ubuntu/Linux Mint
#   dist/adb-phone-explorer-<version>-1-x86_64.pkg.tar.zst Arch/Manjaro
#   dist/ADBPhoneExplorer-<version>-linux-x64.tar.gz       portable Linux build
#   dist/ADBPhoneExplorer-<version>-win-x64.zip            Windows (portable, no installer needed)
#   dist/ADBPhoneExplorer-<version>-osx-arm64.zip          macOS Apple Silicon (.app bundle)
#   dist/ADBPhoneExplorer-<version>-osx-x64.zip            macOS Intel (.app bundle)
#
# Usage:
#   ./package.sh              # all platforms that can be built here
#   ./package.sh deb arch     # only the selected ones (deb, arch, tar, win, macos)
#
# The version is taken from Directory.Build.props (single source of truth).
set -euo pipefail

cd "$(dirname "$0")"

ROOT="$PWD"
DOTNET="$(scripts/pick-dotnet.sh)"
VERSION="$(sed -n 's/.*<Version>\(.*\)<\/Version>.*/\1/p' Directory.Build.props | head -1)"
PROJECT="src/ADBPhoneExplorer.App/ADBPhoneExplorer.App.csproj"
DIST="$ROOT/dist"
BUILD="$ROOT/build"
ICONS="$ROOT/packaging/icons"
MAINTAINER_NAME="Pavel Lobkov"
MAINTAINER_CONTACT="https://linkedin.com/in/pavellobkov"
MAINTAINER="$MAINTAINER_NAME $MAINTAINER_CONTACT"
DEB_PACKAGE="adb-phone-explorer"
DESCRIPTION="Mobile Device Manager for Android phones over ADB"

if [ -z "$VERSION" ]; then
    echo "!! version not found in Directory.Build.props" >&2
    exit 1
fi

TARGETS=("$@")
if [ ${#TARGETS[@]} -eq 0 ]; then
    TARGETS=(deb arch tar win macos)
fi

want() {
    for target in "${TARGETS[@]}"; do
        [ "$target" = "$1" ] && return 0
    done
    return 1
}

echo "== ADB Phone Explorer $VERSION =="
echo "   dotnet: $DOTNET"
mkdir -p "$DIST" "$BUILD"

# ---------------------------------------------------------------------------- publish

publish() {
    local rid="$1" output="$2"
    echo "== publish $rid =="
    rm -rf "$output"
    "$DOTNET" publish "$PROJECT" -c Release -r "$rid" --self-contained true \
        -p:Version="$VERSION" -p:InformationalVersion="$VERSION" \
        -p:DebugType=none -p:DebugSymbols=false \
        -o "$output" -v q -nologo >/dev/null
    if [ ! -x "$output/ADBPhoneExplorer" ] && [ ! -f "$output/ADBPhoneExplorer.exe" ]; then
        echo "!! publish failed for $rid" >&2
        exit 1
    fi
}

# ---------------------------------------------------------------------------- helpers

copy_icons() {
    local root="$1"          # install root, e.g. build/debroot
    local prefix="$2"        # /usr
    for size in 16 22 24 32 48 64 96 128 256 512; do
        local dir="$root$prefix/share/icons/hicolor/${size}x${size}/apps"
        mkdir -p "$dir"
        cp "$ICONS/adb-phone-explorer-$size.png" "$dir/adb-phone-explorer.png"
    done
}

copy_app_files() {
    local root="$1"          # install root
    local prefix="$2"        # /usr
    local appdir="$3"        # directory with the published files
    local bindir="$root$prefix/bin"
    local libdir="$root$prefix/lib/adb-phone-explorer"

    rm -rf "$libdir"
    mkdir -p "$libdir" "$bindir" "$root$prefix/share/applications"
    cp -a "$appdir/." "$libdir/"
    chmod +x "$libdir/ADBPhoneExplorer"
    cp "$ROOT/packaging/adb-phone-explorer.sh" "$bindir/adb-phone-explorer"
    chmod +x "$bindir/adb-phone-explorer"
    cp "$ROOT/packaging/adb-phone-explorer.desktop" "$root$prefix/share/applications/adb-phone-explorer.desktop"
    copy_icons "$root" "$prefix"
}

# ---------------------------------------------------------------------------- .deb (Linux Mint)

if want deb; then
    echo "== deb =="
    publish linux-x64 "$BUILD/linux-x64"
    DEBROOT="$BUILD/debroot"
    rm -rf "$DEBROOT"
    copy_app_files "$DEBROOT" /usr "$BUILD/linux-x64"

    INSTALLED_SIZE="$(du -sk "$DEBROOT/usr" | cut -f1)"
    mkdir -p "$DEBROOT/DEBIAN"
    cat > "$DEBROOT/DEBIAN/control" <<EOF
Package: $DEB_PACKAGE
Version: $VERSION
Section: utils
Priority: optional
Architecture: amd64
Installed-Size: $INSTALLED_SIZE
Maintainer: $MAINTAINER
Homepage: https://github.com/pavellobkov/ADBPhoneExplorer
Description: $DESCRIPTION
 View and edit Android contacts, call log, SMS, bookmarks, calendar and files
 from the computer. Everything goes through the Android content provider over
 ADB: no root access is required and nothing is installed on the phone.
 Features: contact editing, vCard/CSV import and export, multi-sync with a file,
 file browser, skins, nine interface languages and a demo mode.
EOF
    cat > "$DEBROOT/DEBIAN/postinst" <<'EOF'
#!/bin/sh
set -e
if [ -x /usr/bin/gtk-update-icon-cache ]; then
    gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
fi
if [ -x /usr/bin/update-desktop-database ]; then
    update-desktop-database -q /usr/share/applications || true
fi
exit 0
EOF
    cat > "$DEBROOT/DEBIAN/postrm" <<'EOF'
#!/bin/sh
set -e
if [ -x /usr/bin/gtk-update-icon-cache ]; then
    gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
fi
if [ -x /usr/bin/update-desktop-database ]; then
    update-desktop-database -q /usr/share/applications || true
fi
exit 0
EOF
    chmod 755 "$DEBROOT/DEBIAN/postinst" "$DEBROOT/DEBIAN/postrm"
    mkdir -p "$DEBROOT/usr/share/doc/$DEB_PACKAGE"
    cp "$ROOT/LICENSE" "$DEBROOT/usr/share/doc/$DEB_PACKAGE/copyright"
    cat > "$DEBROOT/usr/share/doc/$DEB_PACKAGE/changelog.Debian" <<EOF
$DEB_PACKAGE ($VERSION) stable; urgency=medium

  * Release $VERSION.

 -- $MAINTAINER  $(date -R)
EOF
    gzip -9n "$DEBROOT/usr/share/doc/$DEB_PACKAGE/changelog.Debian"
    dpkg-deb --build --root-owner-group "$DEBROOT" "$DIST/${DEB_PACKAGE}_${VERSION}_amd64.deb" >/dev/null
    echo "   -> dist/${DEB_PACKAGE}_${VERSION}_amd64.deb"
fi

# ---------------------------------------------------------------------------- Arch (Manjaro)

if want arch; then
    echo "== arch =="
    publish linux-x64 "$BUILD/linux-x64"
    PKGROOT="$BUILD/archroot"
    rm -rf "$PKGROOT"
    copy_app_files "$PKGROOT" /usr "$BUILD/linux-x64"

    # .PKGINFO describes the package to pacman.
    TOTAL=''
    while IFS= read -r -d '' file; do
        TOTAL+="$file"$'\n'
    done < <(cd "$PKGROOT" && find . -type f -print0)

    cat > "$PKGROOT/.PKGINFO" <<EOF
# Generated by package.sh
pkgname = $DEB_PACKAGE
pkgbase = $DEB_PACKAGE
pkgver = $VERSION-1
pkgdesc = $DESCRIPTION
url = https://github.com/pavellobkov/ADBPhoneExplorer
builddate = $(date +%s)
packager = $MAINTAINER
size = $(du -sb "$PKGROOT/usr" | cut -f1)
arch = x86_64
license = MIT
depend = gtk3
depend = glibc
depend = fontconfig
depend = freetype2
provides = $DEB_PACKAGE
EOF

    ARCH_PKG="$DIST/${DEB_PACKAGE}-${VERSION}-1-x86_64.pkg.tar.zst"
    tar --zstd -cf "$ARCH_PKG" -C "$PKGROOT" .PKGINFO usr
    echo "   -> dist/$(basename "$ARCH_PKG")"
fi

# ---------------------------------------------------------------------------- portable Linux

if want tar; then
    echo "== tar =="
    [ -d "$BUILD/linux-x64" ] || publish linux-x64 "$BUILD/linux-x64"
    STAGE="$BUILD/tarstage/ADBPhoneExplorer-$VERSION"
    rm -rf "$BUILD/tarstage"
    mkdir -p "$STAGE"
    cp -a "$BUILD/linux-x64/." "$STAGE/"
    cp "$ROOT/packaging/adb-phone-explorer.desktop" "$STAGE/"
    cp "$ICONS/adb-phone-explorer-256.png" "$STAGE/adb-phone-explorer.png"
    cat > "$STAGE/install.sh" <<'EOF'
#!/bin/sh
# Registers the desktop entry and the icon for the current user (no root needed).
set -e
here="$(cd "$(dirname "$0")" && pwd)"
data="${XDG_DATA_HOME:-$HOME/.local/share}"
mkdir -p "$data/applications" "$data/icons/hicolor/256x256/apps"
cp "$here/adb-phone-explorer.desktop" "$data/applications/adb-phone-explorer.desktop"
cp "$here/adb-phone-explorer.png" "$data/icons/hicolor/256x256/apps/adb-phone-explorer.png"
sed -i "s|^Exec=.*|Exec=$here/ADBPhoneExplorer|" "$data/applications/adb-phone-explorer.desktop"
gtk-update-icon-cache -q -t -f "$data/icons/hicolor" 2>/dev/null || true
update-desktop-database -q "$data/applications" 2>/dev/null || true
echo "Installed: $data/applications/adb-phone-explorer.desktop"
EOF
    chmod +x "$STAGE/install.sh" "$STAGE/ADBPhoneExplorer"
    tar -czf "$DIST/ADBPhoneExplorer-$VERSION-linux-x64.tar.gz" -C "$BUILD/tarstage" "ADBPhoneExplorer-$VERSION"
    echo "   -> dist/ADBPhoneExplorer-$VERSION-linux-x64.tar.gz"
fi

# ---------------------------------------------------------------------------- Windows

if want win; then
    echo "== windows =="

    # Both architectures: the 64-bit build next to the 32-bit one.
    for win_arch in x64 x86; do
        if [ "$win_arch" = "x64" ]; then
            win_bits=64
        else
            win_bits=32
        fi

        echo "   -- win-$win_arch"
        publish "win-$win_arch" "$BUILD/win-$win_arch"

        STAGE="$BUILD/winstage-$win_arch/ADBPhoneExplorer-$VERSION-win-$win_arch"
        rm -rf "$BUILD/winstage-$win_arch"
        mkdir -p "$STAGE"
        cp -a "$BUILD/win-$win_arch/." "$STAGE/"
        cat > "$STAGE/ADB Phone Explorer.cmd" <<'EOF'
@echo off
start "" "%~dp0ADBPhoneExplorer.exe" %*
EOF
        cat > "$STAGE/README.txt" <<'EOF'
ADB Phone Explorer — portable Windows build
===========================================

Run "ADBPhoneExplorer.exe" (or "ADB Phone Explorer.cmd").

The archive is self-contained: the .NET runtime is included, nothing else has to be installed.

IMPORTANT: adb.exe is NOT included.
-----------------------------------
The application talks to the phone through the ADB server, so Android SDK Platform-Tools are
required. If adb.exe is not installed yet, download "platform-tools-latest-windows.zip" from
https://developer.android.com/studio/releases/platform-tools (about 8 MB), unpack it, and then
either press Settings -> Connection -> "Browse..." and select adb.exe, or put the platform-tools
folder next to ADBPhoneExplorer.exe. The application can also download them itself: on the first
connection it offers to fetch the official archive, and Settings -> Connection ->
"Download Platform-Tools..." does the same on demand.

Automatic search order: PATH, %ANDROID_HOME% / %ANDROID_SDK_ROOT%, the application folder,
%LOCALAPPDATA%\Android\Sdk\platform-tools (Android Studio default),
%USERPROFILE%\platform-tools, C:\platform-tools.
EOF
        if command -v zip >/dev/null 2>&1; then
            (cd "$BUILD/winstage-$win_arch" && zip -q -r -9 "$DIST/ADBPhoneExplorer-$VERSION-win-$win_arch.zip" "ADBPhoneExplorer-$VERSION-win-$win_arch")
            echo "   -> dist/ADBPhoneExplorer-$VERSION-win-$win_arch.zip"
        else
            tar -czf "$DIST/ADBPhoneExplorer-$VERSION-win-$win_arch.tar.gz" -C "$BUILD/winstage-$win_arch" "ADBPhoneExplorer-$VERSION-win-$win_arch"
            echo "   -> dist/ADBPhoneExplorer-$VERSION-win-$win_arch.tar.gz (zip is not installed)"
        fi

        # A real installer (NSIS) is built when makensis is available.
        if NSIS_INFO="$(./scripts/pick-nsis.sh 2>/dev/null)"; then
            MAKENSIS="${NSIS_INFO%%$'\t'*}"
            NSIS_DIR="${NSIS_INFO#*$'\t'}"
            (
                cd "$ROOT/packaging/windows"
                NSISDIR="$NSIS_DIR" "$MAKENSIS" -V2 \
                    -DVERSION="$VERSION" \
                    -DBITS="$win_bits" \
                    -DSOURCE_DIR="$BUILD/win-$win_arch" \
                    -DOUT_FILE="$DIST/ADBPhoneExplorer-$VERSION-win-$win_arch-setup.exe" \
                    -DICON_FILE="$ICONS/adb-phone-explorer.ico" \
                    installer.nsi
            ) >"$BUILD/nsis-$win_arch.log" 2>&1 \
                || { echo "!! makensis failed for win-$win_arch, see build/nsis-$win_arch.log" >&2; tail -5 "$BUILD/nsis-$win_arch.log"; }

            if [ -f "$DIST/ADBPhoneExplorer-$VERSION-win-$win_arch-setup.exe" ]; then
                echo "   -> dist/ADBPhoneExplorer-$VERSION-win-$win_arch-setup.exe"
            fi
        else
            echo "   makensis not found — the Windows installer (.exe) is skipped, portable ZIP only"
        fi
    done
fi

# ---------------------------------------------------------------------------- macOS

make_app_bundle() {
    local rid="$1" apparch="$2"
    publish "$rid" "$BUILD/$rid"

    local stage="$BUILD/macstage-$rid"
    local app="$stage/ADBPhoneExplorer.app"
    rm -rf "$stage"
    mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
    cp -a "$BUILD/$rid/." "$app/Contents/MacOS/"
    chmod +x "$app/Contents/MacOS/ADBPhoneExplorer"

    python3 "$ROOT/tools/make_icons.py" >/dev/null
    python3 - "$ICONS" "$app/Contents/Resources/adb-phone-explorer.icns" <<'PY'
import sys
from pathlib import Path
from PIL import Image

source = Path(sys.argv[1]) / "adb-phone-explorer-512.png"
target = Path(sys.argv[2])
image = Image.open(source)
image.save(target, format="ICNS")
print(f"{target} {target.stat().st_size} bytes")
PY

    cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key><string>ADB Phone Explorer</string>
    <key>CFBundleDisplayName</key><string>ADB Phone Explorer</string>
    <key>CFBundleIdentifier</key><string>com.pavellobkov.adbphoneexplorer</string>
    <key>CFBundleVersion</key><string>$VERSION</string>
    <key>CFBundleShortVersionString</key><string>$VERSION</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleExecutable</key><string>ADBPhoneExplorer</string>
    <key>CFBundleIconFile</key><string>adb-phone-explorer</string>
    <key>CFBundleInfoDictionaryVersion</key><string>6.0</string>
    <key>LSMinimumSystemVersion</key><string>11.0</string>
    <key>NSHighResolutionCapable</key><true/>
    <key>NSPrincipalClass</key><string>NSApplication</string>
</dict>
</plist>
EOF

    if command -v zip >/dev/null 2>&1; then
        (cd "$stage" && zip -q -r -9 "$DIST/ADBPhoneExplorer-$VERSION-$apparch.zip" "ADBPhoneExplorer.app")
        echo "   -> dist/ADBPhoneExplorer-$VERSION-$apparch.zip"
    else
        tar -czf "$DIST/ADBPhoneExplorer-$VERSION-$apparch.tar.gz" -C "$stage" "ADBPhoneExplorer.app"
        echo "   -> dist/ADBPhoneExplorer-$VERSION-$apparch.tar.gz"
    fi
}

if want macos; then
    echo "== macos =="
    make_app_bundle osx-arm64 osx-arm64
    make_app_bundle osx-x64 osx-x64
fi

echo
echo "== done: $(ls -1 "$DIST" | wc -l) file(s) in dist/ =="
ls -lh "$DIST"
