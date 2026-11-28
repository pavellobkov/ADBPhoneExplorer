#!/usr/bin/env python3
"""Checks that the version number is the same everywhere.

The single source of truth is <Version> in Directory.Build.props: the packages, the installer,
the macOS bundle and the README all have to use it. Run from the repository root:

    python3 tools/check_versions.py

Exit code 0 — everything matches, 1 — a mismatch was found (the details are printed).
"""

from __future__ import annotations

import re
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent


def read_text(path: Path) -> str:
    return path.read_text(encoding="utf-8")


def main() -> int:
    props = read_text(ROOT / "Directory.Build.props")
    match = re.search(r"<Version>([^<]+)</Version>", props)
    if not match:
        print("!! <Version> is missing in Directory.Build.props")
        return 1

    version = match.group(1).strip()
    problems: list[str] = []

    def expect(name: str, actual: str | None, wanted: str) -> None:
        status = "ok " if actual == wanted else "!! "
        print(f"{status}{name}: {actual!r} (expected {wanted!r})")
        if actual != wanted:
            problems.append(name)

    print(f"== version from Directory.Build.props: {version} ==")

    # 1. README instructions for the packages.
    for name in ("README.md", "README.ru.md"):
        text = read_text(ROOT / name)
        found = re.findall(r"adb-phone-explorer[_-](\d+\.\d+\.\d+)", text)
        expect(f"{name} package names", found[0] if found else None, version)

        setups = re.findall(r"ADBPhoneExplorer-(\d+\.\d+\.\d+)-", text)
        expect(f"{name} archive names", setups[0] if setups else None, version)

    # 2. The installed Debian package.
    debs = sorted((ROOT / "dist").glob("adb-phone-explorer_*_amd64.deb")) if (ROOT / "dist").is_dir() else []
    if debs:
        expect("deb file name", debs[-1].name.split("_")[1], version)
        control = Path("/tmp/adbpe-control-check")
        import subprocess

        result = subprocess.run(
            ["dpkg-deb", "-f", str(debs[-1]), "Version"],
            capture_output=True, text=True, check=False)
        expect("deb control Version", result.stdout.strip() or None, version)

    # 3. The installed Arch package.
    arch = sorted((ROOT / "dist").glob("adb-phone-explorer-*.pkg.tar.zst")) if (ROOT / "dist").is_dir() else []
    if arch:
        import subprocess

        result = subprocess.run(
            ["tar", "--zstd", "-xOf", str(arch[-1]), ".PKGINFO"],
            capture_output=True, text=True, check=False)
        pkgver = re.search(r"^pkgver = (\S+)$", result.stdout, re.MULTILINE)
        expect("arch pkgver", pkgver.group(1) if pkgver else None, f"{version}-1")
        # adb-phone-explorer-1.0.2-1-x86_64.pkg.tar.zst
        expect("arch file name", arch[-1].name.replace(".pkg.tar.zst", "").split("-")[3], version)

    # 4. The macOS bundles inside the zip archives.
    for name in ("osx-arm64", "osx-x64"):
        archives = sorted((ROOT / "dist").glob(f"ADBPhoneExplorer-*-{name}.zip")) if (ROOT / "dist").is_dir() else []
        if not archives:
            continue

        expect(f"macOS {name} archive name", archives[-1].name.split("-")[1], version)
        with zipfile.ZipFile(archives[-1]) as archive:
            plist = next((entry for entry in archive.namelist() if entry.endswith("Info.plist")), None)
            if plist is None:
                problems.append(f"macOS {name}: Info.plist is missing")
                print(f"!! macOS {name}: Info.plist is missing")
                continue

            content = archive.read(plist).decode("utf-8")
            short = re.search(r"<key>CFBundleShortVersionString</key>\s*<string>([^<]+)</string>", content)
            expect(f"macOS {name} CFBundleShortVersionString", short.group(1) if short else None, version)

    # 5. The Windows installers (x64 and x86) and the portable archives.
    for arch in ("x64", "x86"):
        setups = sorted((ROOT / "dist").glob(f"ADBPhoneExplorer-*-win-{arch}-setup.exe")) if (ROOT / "dist").is_dir() else []
        if setups:
            expect(f"Windows {arch} setup name", setups[-1].name.split("-")[1], version)

        portables = sorted((ROOT / "dist").glob(f"ADBPhoneExplorer-*-win-{arch}.zip")) if (ROOT / "dist").is_dir() else []
        if portables:
            expect(f"Windows {arch} zip name", portables[-1].name.split("-")[1], version)

    # 6. The application must not contain a hardcoded version: it reads the assembly version.
    about = read_text(ROOT / "src" / "ADBPhoneExplorer.App" / "Views" / "AboutWindow.axaml.cs")
    if "GetName().Version" not in about:
        problems.append("AboutWindow no longer reads the assembly version")
        print("!! AboutWindow no longer reads the assembly version")

    print()
    if problems:
        print(f"!! mismatches: {len(problems)}")
        for item in problems:
            print("   - " + item)
        return 1

    print("every artefact uses the same version")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
