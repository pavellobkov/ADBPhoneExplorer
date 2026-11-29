# Releases

Every version of ADB Phone Explorer, its artefacts and the way to publish a new release.
The files themselves live in [`dist/`](dist) of this repository; the published releases are on the
[GitHub releases page](https://github.com/pavellobkov/ADBPhoneExplorer/releases).

The version comes from a single place — `<Version>` in [`Directory.Build.props`](Directory.Build.props);
`./build.sh` verifies that every artefact uses it (`tools/check_versions.py`).

---

## 1.0.4

Highlights:

* **Contact import works on Android 13 and newer.** Two reasons were found: the exported vCard did
  not fold long lines (the phone's Contacts app answered "cannot read the file"), and a `file://`
  URI is not readable by another application there. The file is now folded properly and passed
  through a MediaStore content URI with a read grant; the import activity is opened explicitly, so
  there is no "open with" chooser any more. The application waits for the confirmation on the phone
  and reports how many contacts were really imported.
* **Editing and deleting a contact no longer re-read the whole address book**: the phone is updated
  and only the affected row is updated in the table.
* Contact card: the copy links moved above the main buttons, the duplicated links inside the body
  and the "save photo to a file" link were removed.
* The error dialog can always be closed (scrollable message, limited height, `Esc`, resizable).
* **Windows x86 build** next to the x64 one (installer and portable ZIP); the Windows installer
  upgrades a previous version in place (asks to close a running app, removes stale files, keeps one
  "Apps & features" entry).
* Settings: clicking a phone in the device list fills the Wi-Fi address and port; a network scan
  ("Find on the network") finds phones that returned to Wi-Fi; stale adb entries are skipped
  instead of hanging the window (connection attempts run off the UI thread, fail in 15 s and can be
  cancelled with "Stop").
* Main window: action buttons on the first toolbar row, search / phone / appearance on the second
  one (left aligned). Closing the window asks for confirmation. The status bar shows how long the
  read took.
* Call log: "incoming" and "outgoing" folders. File browser: the SD card and sub-folders list their
  contents (full paths for the ADB sync protocol). 256×256 window icon, so the taskbar no longer
  shows a placeholder.
* Android SDK Platform-Tools can be downloaded from the application when `adb` is missing; `adb` is
  searched in the Android SDK folders, not only in `PATH`.
* Demo data: "Kolchak St. 12, Saint Petersburg" instead of the previous Moscow address.

Artefacts:

```text
adb-phone-explorer_1.0.4_amd64.deb                     Debian / Ubuntu / Linux Mint
adb-phone-explorer-1.0.4-1-x86_64.pkg.tar.zst          Arch / Manjaro
ADBPhoneExplorer-1.0.4-linux-x64.tar.gz                portable Linux build
ADBPhoneExplorer-1.0.4-win-x64-setup.exe               Windows installer, 64-bit
ADBPhoneExplorer-1.0.4-win-x86-setup.exe               Windows installer, 32-bit
ADBPhoneExplorer-1.0.4-win-x64.zip                     portable Windows build, 64-bit
ADBPhoneExplorer-1.0.4-win-x86.zip                     portable Windows build, 32-bit
ADBPhoneExplorer-1.0.4-osx-arm64.zip                   macOS, Apple Silicon
ADBPhoneExplorer-1.0.4-osx-x64.zip                     macOS, Intel
```

## 1.0.2

* Automatic search for `adb` in the Android SDK folders (`%LOCALAPPDATA%\Android\Sdk\platform-tools`
  and friends) and a readable error when it is not found.
* "Browse…" and "Download Platform-Tools…" buttons in **Settings → Connection**.
* Contact card and contact editor close on `Esc` — also when a form field has the focus.
* Date fields (birthday, new event) no longer fail with `InvalidCastException`.
* Call log: "incoming" and "outgoing" folders next to "all" and "missed".
* File browser: the SD card and every subfolder list their contents (full paths are composed for
  the ADB sync protocol).
* 256×256 window icon, so the taskbar shows the application icon instead of a generic one.
* Tagline "Mobile Device Manager" in all nine languages.
* Windows installer (NSIS) with an uninstaller; packages for Linux Mint, Manjaro, Windows, macOS.

## 1.0.1

* Version number moved to a single place (`Directory.Build.props`).
* Developer details and the project link in the "About" window.
* All source comments translated to English; code style and localisation cleanups.

## 1.0.0

* First public version: contacts (view, search, edit, photos, vCard/CSV), call log, SMS, bookmarks,
  calendar, file browser, backups, multi-sync, skins, nine languages, demo mode.

---

## Publishing a release

1. Bump `<Version>` in `Directory.Build.props` (and the version strings in both READMEs).
2. Build everything and check it:

   ```bash
   ./build.sh               # build + version check + unit tests
   ./screenshots.sh         # headless UI run + screenshot checks
   ./package.sh             # all artefacts into dist/
   ```

3. Add the release notes to this file.
4. Commit the sources and the new `dist/` files.
5. Create the release on GitHub (the tag is `v<version>`):

   ```bash
   git tag v1.0.4
   git push origin main --tags
   gh release create v1.0.4 dist/* --title "ADB Phone Explorer 1.0.4" --notes-file RELEASES.md
   ```

   Without the GitHub CLI, attach the same files to the release manually on the web page.
