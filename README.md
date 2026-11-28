# ADB Phone Explorer

**English** · [Русский](README.ru.md)

> **Independent project.** ADB Phone Explorer is inspired by the convenience of
> [MyPhoneExplorer](https://www.fjsoft.at/), but it is not affiliated with it and does not use
> its code. All code, algorithms and UI were written from scratch. Licensed under MIT.

Desktop client for viewing and **editing Android phone contacts through ADB** — no root, nothing
installed on the phone. Works on Linux (Linux Mint, Manjaro) and Windows.

![Main window](docs/screenshots/main-contacts.png)

| | |
|---|---|
| **Contacts** | table view, search, sorting, editing, photos, vCard/CSV import and export |
| **Phone data** | call log, SMS, bookmarks, calendar events, file browser (storage + SD card) |
| **Tray & notifications** | tray icon, incoming call / SMS notifications, answer and hang up from the PC |
| **Extras** | multi-sync with a vCard file, backups, demo mode with a virtual phone |
| **Looks** | 7 skins, light/dark flavour, 9 interface languages |

---

## Requirements

| Component | Version | Check |
|---|---|---|
| .NET SDK | 8.0 or newer | `dotnet --version` |
| .NET runtime | 8.0 **or any newer** — target is `net8.0`, `RollForward=LatestMajor` lets it run on 9/10/11 | `dotnet --list-runtimes` |
| adb (platform-tools) | any current version | `adb version` |
| Phone | Android 6.0+ with USB debugging enabled | |

Only `dotnet` and `adb` are needed. If several .NET installations exist (`~/.dotnet` and
`/usr/lib/dotnet`), the scripts pick a suitable one (`scripts/pick-dotnet.sh`).

> **Windows: `adb.exe` is not included in the installer.** On Linux adb comes with the system package
> (`adb` / `android-tools`), but on Windows you have to download it yourself if it is not installed
> yet — see [Android SDK Platform-Tools](https://developer.android.com/studio/releases/platform-tools)
> (`platform-tools-latest-windows.zip`, about 8 MB). The application can also download it for you:
> on the first connection it offers to fetch the official archive and unpack it into its own data
> folder, and **Settings → Connection → "Download Platform-Tools…"** does the same on demand.

**Linux Mint (Ubuntu-based):**

```bash
sudo apt update && sudo apt install -y dotnet-sdk-8.0 adb
```

**Manjaro / Arch Linux:**

```bash
sudo pacman -S --needed dotnet-sdk dotnet-runtime android-tools
# then use the same ./build.sh and ./run.sh
```

**Windows:** install platform-tools (`adb.exe`) — the installer of the app does not include it.
Either download `platform-tools-latest-windows.zip` from
<https://developer.android.com/studio/releases/platform-tools>, unpack it and press
**Settings → Connection → "Browse…"** to point at `adb.exe` (or put the `platform-tools` folder next
to `ADBPhoneExplorer.exe`), or let the application download it: the first connection offers to fetch
the official archive, and the "Download Platform-Tools…" button in the settings does the same.
The automatic search looks in `PATH`, in `%ANDROID_HOME%`/`%ANDROID_SDK_ROOT%`, next to its own
executable, in `%LOCALAPPDATA%\Android\Sdk\platform-tools` (the Android Studio default),
in `%USERPROFILE%\platform-tools` and in `C:\platform-tools`.

---

## Build and run

```bash
./build.sh    # restore + build (Release) + run the unit tests
./run.sh      # start the application (builds first if needed)
./package.sh  # build packages for Mint/Debian, Manjaro, Windows and macOS (into dist/)
```

To get the application into the menu and to make the taskbar show its own icon, register the
desktop entry for the current user (the packages do this automatically):

```bash
./scripts/install-desktop.sh     # add to the menu + install the icon theme files
./scripts/install-desktop.sh --uninstall
```

The app is a normal framework-dependent .NET application; to try the UI without a phone,
enable **demo mode** in Settings → Connection (`Demo`).

### Install from a package

Prebuilt packages are committed to [dist](dist) in this repository. The Debian/Ubuntu/Linux Mint
package is called **`adb-phone-explorer`**:

```bash
sudo apt install ./dist/adb-phone-explorer_1.0.2_amd64.deb   # install (apt resolves it locally)
adb-phone-explorer                                           # start from a terminal
apt policy adb-phone-explorer                                # installed version
sudo apt remove adb-phone-explorer                           # uninstall
```

Manjaro/Arch: `sudo pacman -U dist/adb-phone-explorer-1.0.2-1-x86_64.pkg.tar.zst`.
Windows: run `ADBPhoneExplorer-1.0.2-win-x64-setup.exe` (NSIS installer with Start-menu and desktop
shortcuts plus an uninstaller) or unpack the portable `ADBPhoneExplorer-1.0.2-win-x64.zip`.
macOS: unpack `ADBPhoneExplorer-1.0.2-osx-*.zip` and drag the `.app` bundle to `/Applications`.
All builds are self-contained (the .NET runtime is inside), but **none of them includes `adb.exe`** —
on Windows download Android SDK Platform-Tools (see [Requirements](#requirements)), install the
`adb` package on Linux. The Windows installer is compiled on Linux with NSIS (`makensis`); an `.msi`
would need WiX on a Windows machine — WiX refuses to build on Linux.
The packages are built by `./package.sh`; the version comes from `Directory.Build.props`.

### Connecting a real phone

1. Enable *Developer options → USB debugging* on the phone.
2. Plug it in and allow the debugging prompt on the phone.
3. `adb devices` must show the device in the `device` state.
4. In the app: **File → Connect to the phone** (or `Ctrl+K`), or choose the phone from the list
   of connected devices. Wi-Fi ADB is supported too (`Settings → Connection → Wi-Fi`).

---

## Screenshots

| | |
|---|---|
| ![Contacts](docs/screenshots/main-contacts.png) | ![Calls](docs/screenshots/main-calls.png) |
| ![Messages](docs/screenshots/main-messages.png) | ![Calendar](docs/screenshots/main-events.png) |
| ![File browser](docs/screenshots/file-browser.png) | ![Contact card](docs/screenshots/contact-card.png) |
| ![Edit contact](docs/screenshots/edit-contact.png) | ![Settings](docs/screenshots/settings-connection.png) |

Full gallery: [docs/screenshots](docs/screenshots).

---

## Languages

English, Русский, Deutsch, Ελληνικά are fully translated. Español, Français, Italiano,
Қазақша and Српски ship with a base UI translation; any missing string falls back to English.
Change the language in **View → Language** or in Settings.

**Adding a translation.** UI strings live in `docs/i18n/*.json`; the key is the Russian source
string (it is also the fallback). Edit the JSON, then regenerate the catalog:

```bash
python3 tools/i18n.py sync      # collect new keys from the code, report the gaps
python3 tools/i18n.py generate  # regenerate StringCatalog.g.cs
```

Code comments are written in English.

## What the app does with the phone

Every operation is an `adb shell` command executed through the Android content provider
(`content://com.android.contacts`) — no root and no installation on the phone:

```bash
content query --uri content://com.android.contacts/raw_contacts
content query --uri content://com.android.contacts/data --where "mimetype IN (…)"
```

Only the mimetypes the app actually needs are read (≈8 500 rows instead of the whole `data`
table on a real phone), and data is read in chunks so the contact list fills progressively.

## Limitations

* Photos: some firmware (e.g. Samsung) does not serve the photo BLOB over ADB — the card explains
  this and offers "set photo from file" (sent through vCard).
* Writes to read-only accounts (Exchange) are not possible.
* MMS and two-way SMS/calendar sync are out of scope (read-only for those tables).
* **Bluetooth is not supported and will not be soon.** ADB knows only two transports: USB and
  TCP/IP (Wi-Fi). Android has no ADB-over-Bluetooth channel, so a Bluetooth connection would need a
  bridge on the phone first — a helper app, or Bluetooth tethering/PAN and then the usual TCP/IP
  transport. That is a long-term idea, not a near-term feature: use USB or Wi-Fi ADB instead
  (`Settings → Connection → Wi-Fi`).

## Troubleshooting

| Symptom | Reason / solution |
|---|---|
| "Device not found" | Check the cable and USB debugging; `adb devices` must show `device` |
| `Permission Denial` for contacts | Rare firmware without `shell` access; see `docs/ANDROID_CONTENT_PROVIDER.md` |
| Long contact list takes a while | The whole data table would be slow; the app filters by mimetype and reads in chunks |
| "Can it work over Bluetooth?" | No — ADB has no Bluetooth transport; USB or Wi-Fi ADB only |
| App freezes after the desktop resumes | Check the system journal — a Cinnamon/muffin crash after S3 resume is a system issue, not the app |

## License

MIT — see [LICENSE](LICENSE).

Developer: **Pavel Lobkov** — <https://linkedin.com/in/pavellobkov>
