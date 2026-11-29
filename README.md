# ADB Phone Explorer

[![ADBPhoneExplorer | AlternativeTo](https://alternativeto.net/static/badges/badge-compact-color.svg)](https://alternativeto.net/software/adbphoneexplorer/about/?utm_source=badge&utm_medium=referral)

![GitHub release (latest by date)](https://img.shields.io/github/v/release/pavellobkov/ADBPhoneExplorer)
![GitHub License](https://img.shields.io/github/license/pavellobkov/ADBPhoneExplorer)
![Platform](https://img.shields.io/badge/platform-Linux%20%7C%20Windows%20%7C%20macOS-blue)

**English** · [Русский](README.ru.md)

> **Independent project.** ADB Phone Explorer is inspired by the convenience of
> [MyPhoneExplorer](https://www.fjsoft.at/), but it is not affiliated with it and does not use
> its code. All code, algorithms and UI were written from scratch. Licensed under MIT.

Desktop client for viewing and **editing Android phone contacts through ADB** — no root, nothing
installed on the phone. Works on Linux (Linux Mint, Manjaro), Windows and macOS.

> ### ⚠️ The phone's first connection is always over USB
>
> Android starts listening for ADB over Wi-Fi **only after `adb tcpip 5555` has been executed once**,
> and that command needs a USB cable (or a rooted phone). So the order is always:
>
> **1) USB cable → 2) `adb tcpip 5555` (the app does it for you) → 3) Wi-Fi.**
>
> Wi-Fi is a *follow-up*, not a replacement: a brand-new phone, or a phone that has just rebooted,
> is **invisible over Wi-Fi** until you plug the cable in once. The same is true for a second phone.
> Details: [Connecting a real phone → Wi-Fi ADB](#wi-fi-adb--one-usb-connection-first).

| | |
|---|---|
| **Contacts** | table view, search, sorting, editing, photos, vCard/CSV import and export |
| **Phone data** | call log (all / incoming / outgoing / missed), SMS, bookmarks, calendar, file browser |
| **Tray & notifications** | tray icon, incoming call / SMS notifications, answer and hang up from the PC |
| **Extras** | multi-sync with a vCard file, backups, demo mode with a virtual phone |
| **Looks** | 7 skins, light/dark flavour, 9 interface languages |

---

## Screenshots

![Main window](docs/screenshots/main-contacts.png)

| | |
|---|---|
| ![Contacts](docs/screenshots/main-contacts.png) | ![Calls](docs/screenshots/main-calls.png) |
| ![Messages](docs/screenshots/main-messages.png) | ![Calendar](docs/screenshots/main-events.png) |
| ![File browser](docs/screenshots/file-browser.png) | ![Contact card](docs/screenshots/contact-card.png) |
| ![Edit contact](docs/screenshots/edit-contact.png) | ![Settings](docs/screenshots/settings-connection.png) |

Full gallery: [docs/screenshots](docs/screenshots).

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

**Linux Mint (Ubuntu-based):**

```bash
sudo apt update && sudo apt install -y dotnet-sdk-8.0 adb
```

**Manjaro / Arch Linux:**

```bash
sudo pacman -S --needed dotnet-sdk dotnet-runtime android-tools
# then use the same ./build.sh and ./run.sh
```

**Windows:** install platform-tools (`adb.exe`) — no package of the application includes it.
Download `platform-tools-latest-windows.zip` from
<https://developer.android.com/studio/releases/platform-tools>, unpack it and press
**Settings → Connection → "Browse…"** to point at `adb.exe` (or put the `platform-tools` folder next
to `ADBPhoneExplorer.exe`). The application can also download it: the first connection offers to
fetch the official archive, and **Settings → Connection → "Download Platform-Tools…"** does the same.
The automatic search looks in `PATH`, in `%ANDROID_HOME%`/`%ANDROID_SDK_ROOT%`, next to its own
executable, in `%LOCALAPPDATA%\Android\Sdk\platform-tools` (the Android Studio default),
in `%USERPROFILE%\platform-tools` and in `C:\platform-tools`.

---

## Install from a package

Prebuilt packages are committed to [dist](dist) in this repository; the same files are published
on the [releases page](RELEASES.md). All builds are self-contained (the .NET runtime is inside),
but **none of them includes `adb.exe`** — see the requirements above.

**Linux Mint / Ubuntu / Debian** — the package is called **`adb-phone-explorer`**:

```bash
sudo apt install ./dist/adb-phone-explorer_1.0.4_amd64.deb   # install or upgrade in place
adb-phone-explorer                                           # start from a terminal
apt policy adb-phone-explorer                                # installed version
sudo apt remove adb-phone-explorer                           # uninstall
```

**Manjaro / Arch Linux**:

```bash
sudo pacman -U dist/adb-phone-explorer-1.0.4-1-x86_64.pkg.tar.zst
```

**Windows** — run the installer, it upgrades a previous version in place and adds an entry to
"Apps & features":

```text
ADBPhoneExplorer-1.0.4-win-x64-setup.exe   (64-bit systems)
ADBPhoneExplorer-1.0.4-win-x86-setup.exe   (32-bit systems)
```

The portable variants `ADBPhoneExplorer-1.0.4-win-x64.zip` / `-win-x86.zip` work without
installation (unpack and run).

**macOS** (not tested) — unpack the archive matching your Mac and drag the bundle to `/Applications`:

```text
ADBPhoneExplorer-1.0.4-osx-arm64.zip   (Apple Silicon)
ADBPhoneExplorer-1.0.4-osx-x64.zip     (Intel)
```

The packages are built by `./package.sh`; the version comes from `Directory.Build.props`. The
Windows installer is compiled on Linux with NSIS (`makensis`) — an `.msi` would need WiX on a
Windows machine, because WiX refuses to build on Linux.

---

## Build and run

```bash
./build.sh    # restore + build (Release) + version check + unit tests
./run.sh      # start the application (builds first if needed)
./package.sh  # build packages for Mint/Debian, Manjaro, Windows (x64/x86) and macOS (into dist/)
```

To get the application into the menu and to make the taskbar show its own icon, register the
desktop entry for the current user (the packages do this automatically):

```bash
./scripts/install-desktop.sh     # add to the menu + install the icon theme files
./scripts/install-desktop.sh --uninstall
```

The app is a normal framework-dependent .NET application; to try the UI without a phone,
enable **demo mode** in Settings → Connection (`Demo`).

### Connecting a real phone

1. Enable *Developer options → USB debugging* on the phone.
2. Plug it in and allow the debugging prompt on the phone.
3. `adb devices` must show the device in the `device` state.
4. In the app: **File → Connect to the phone** (or `Ctrl+K`), or choose the phone from the list
   of connected devices.

### Wi-Fi ADB — one USB connection first

> **A phone is NOT reachable over Wi-Fi until `adb tcpip <port>` has been run over USB at least
> once.** This is how Android works, not a limitation of the application. After a phone reboot the
> TCP mode is gone and the cable is needed again — the first connection of every new phone is USB.

Android listens for ADB over TCP **only after it is switched on once over USB**, so the first
connection is always with a cable:

```bash
adb devices            # the phone must be visible
adb tcpip 5555         # switch adbd to TCP mode (the phone keeps it until it reboots)
adb connect 192.168.1.50:5555
```

The app does the `adb tcpip` step itself when the phone is plugged in: choose
**Settings → Connection → Wi-Fi**, enter the phone's address and port (5555 by default) and press
Connect — the cable may stay plugged in for that first attempt. After a reboot the phone forgets
the TCP mode and the cable is needed again.

Devices with **Android 11+** have *Developer options → Wireless debugging*: it works without a
cable, but the phone must be paired first — the pairing code is entered with the command line
(`adb pair <ip>:<port>` then `adb connect <ip>:<pairing-port-shown-after-pairing>`); the application
does not pair devices yet.

**A phone that came back to Wi-Fi.** adb does not search for phones: when a phone leaves the
network, its entry disappears, and when it returns **nothing connects to it automatically**. Press
**Settings → Connection → "Find on the network"**: the application scans the local network for the
ADB port (5555), runs `adb connect` on what answers and fills the list. Previously used Wi-Fi
phones are remembered and reconnected whenever the device list is refreshed.

**Two phones, or a phone that is still listed after leaving the Wi-Fi network.** ADB keeps a TCP
device in its list for a while after the phone is gone, so the entry may look online while every
command hangs on it. The application checks that the phone really answers (a short `echo` probe):
a dead entry is dropped with `adb disconnect` and the next live phone is used instead — the status
bar says which one, and the settings are updated to it. Each phone keeps its own address, so
switching between them is **Settings → Connection → Wi-Fi** (address) or the device list in the
toolbar.

## Import, export and backups

> ### ⚠️ Contact import needs two taps on the phone
>
> The import is performed by the phone's own **Contacts** application: the application copies a
> vCard file to the phone, opens the import screen and **waits for you**. On the phone you have to
> tap **"Import"** (and confirm the account to import into). If the confirmation is not pressed, no
> contacts are added — the application checks the contact count afterwards and tells you exactly
> that instead of pretending the import worked.

What is supported today:

| Data | Direction | Formats |
|---|---|---|
| **Contacts** | export **and** import (full featured) | vCard 3.0 (`.vcf`) and CSV, also multi-sync against a file |
| **SMS** | export / import | own JSON backup (Advanced → Multi-sync → *SMS and calendar*) |
| **Calendar** | export / import | iCalendar (`.ics`) |

**Only contacts have a complete import/export pipeline** (merging, per-field editing, multi-sync).
SMS and calendar are a simple backup and restore without merging. Call log, bookmarks, MMS,
photos and a full phone-to-phone transfer are **planned for the next releases** — tell us if you
need one of them first.

### Releases

Every version with its artefacts is listed in [RELEASES.md](RELEASES.md); the published releases
are on the GitHub [releases page](https://github.com/pavellobkov/ADBPhoneExplorer/releases).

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
* Imports go through the phone's Contacts application: the vCard file is copied to the phone, the
  import screen opens and "Import" has to be pressed there once. The application waits for the
  result and reports how many contacts were really added (on Android 13+ the file is passed as a
  content URI — a plain `file://` is not readable by another app there).
* Values with a colon (a note like "Автосервис: 10:00 – 21:00" or an address) cannot be written with
  the shell command `content insert` — the tool splits every `--bind` argument on `:`. Such contacts
  are imported through the phone's own contacts application (a vCard file is copied to the phone and
  opened); big imports always go that way — it is both correct and much faster than thousands of
  shell commands. The user confirms the import on the phone once.
* **Bluetooth is not supported yet.** ADB knows only two transports: USB and TCP/IP (Wi-Fi), and
  Android has no ADB-over-Bluetooth channel. A Bluetooth connection needs a bridge on the phone
  first — a helper app, or Bluetooth tethering/PAN and then the usual TCP/IP transport. This is
  planned for a later version: *Bluetooth support is on the roadmap, but not in the nearest
  release* — use USB or Wi-Fi ADB for now (`Settings → Connection → Wi-Fi`).

## Troubleshooting

| Symptom | Reason / solution |
|---|---|
| "Device not found" | Check the cable and USB debugging; `adb devices` must show `device` |
| `adb.exe` was not found (Windows) | Install Android SDK Platform-Tools or let the app download them (Settings → Connection) |
| `Permission Denial` for contacts | Rare firmware without `shell` access; see `docs/ANDROID_CONTENT_PROVIDER.md` |
| Long contact list takes a while | The whole data table would be slow; the app filters by mimetype and reads in chunks |
| Phone is not visible over Wi-Fi | It has to be connected over USB once and switched with `adb tcpip 5555` (the app does it when the cable is plugged in); after a reboot repeat it |
| The import screen appeared on the phone but no contacts were added | Press **"Import"** on the phone — the application only prepares the file; the check afterwards reports the real result |
| "Can it work over Bluetooth?" | Not yet — ADB has no Bluetooth transport, so only USB or Wi-Fi ADB; Bluetooth support is planned for a later version |
| The window hangs after choosing another phone | Fixed since 1.0.4: the connection runs off the UI thread, fails within 15 s and can be cancelled with "Stop"; if it still happens, send `~/.config/ADBPhoneExplorer/diag.log` |
| App freezes after the desktop resumes | Check the system journal — a Cinnamon/muffin crash after S3 resume is a system issue, not the app |

## License

MIT — see [LICENSE](LICENSE).

Developer: **Pavel Lobkov** — <https://linkedin.com/in/pavellobkov>
