; NSIS script of the Windows installer of ADB Phone Explorer.
;
; Built on Linux with makensis (package nsis + nsis-common):
;   makensis -DVERSION=1.0.1 -DSOURCE_DIR=<published app> -DOUT_FILE=<setup.exe> installer.nsi
;
; The published application is self-contained (the .NET runtime is inside), so the installer
; only has to copy the files, create shortcuts and register the uninstaller.

Unicode true

!include "MUI2.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"

!ifndef VERSION
  !define VERSION "1.0.0"
!endif

!ifndef APP_VERSION_4
  !define APP_VERSION_4 "${VERSION}.0"
!endif

!ifndef SOURCE_DIR
  !error "SOURCE_DIR must point to the published win-x64 build"
!endif

!ifndef OUT_FILE
  !define OUT_FILE "ADBPhoneExplorer-${VERSION}-win-x64-setup.exe"
!endif

!ifndef ICON_FILE
  !define ICON_FILE "..\icons\adb-phone-explorer.ico"
!endif

!define APP_NAME "ADB Phone Explorer"
!define APP_EXE "ADBPhoneExplorer.exe"
!define APP_PUBLISHER "Pavel Lobkov"
!define APP_URL "https://github.com/pavellobkov/ADBPhoneExplorer"
!define APP_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ADBPhoneExplorer"

Name "${APP_NAME} ${VERSION}"
OutFile "${OUT_FILE}"
InstallDir "$PROGRAMFILES64\ADB Phone Explorer"
InstallDirRegKey HKLM "Software\ADB Phone Explorer" "InstallDir"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
BrandingText "${APP_NAME} ${VERSION}"
ShowInstDetails show
ShowUninstDetails show

VIProductVersion "${APP_VERSION_4}"
VIAddVersionKey /LANG=1033 "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "FileDescription" "${APP_NAME} ${VERSION} setup"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Copyright (c) 2026 ${APP_PUBLISHER}"
VIAddVersionKey /LANG=1033 "Comments" "${APP_URL}"

!define MUI_ABORTWARNING
!define MUI_ICON "${ICON_FILE}"
!define MUI_UNICON "${ICON_FILE}"
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Run ${APP_NAME}"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Russian"

Section "Application" SecApp
    SectionIn RO
    SetOutPath "$INSTDIR"
    SetOverwrite on

    ; The published build: executable, libraries, runtime.
    File /r "${SOURCE_DIR}\*.*"

    ; Shortcuts: Start menu and desktop.
    CreateDirectory "$SMPROGRAMS\${APP_NAME}"
    CreateShortcut "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0
    CreateShortcut "$SMPROGRAMS\${APP_NAME}\Uninstall ${APP_NAME}.lnk" "$INSTDIR\Uninstall.exe"
    CreateShortcut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0

    ; Uninstaller and the "Add or remove programs" entry.
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    WriteRegStr HKLM "${APP_KEY}" "DisplayName" "${APP_NAME}"
    WriteRegStr HKLM "${APP_KEY}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKLM "${APP_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE}"
    WriteRegStr HKLM "${APP_KEY}" "Publisher" "${APP_PUBLISHER}"
    WriteRegStr HKLM "${APP_KEY}" "URLInfoAbout" "${APP_URL}"
    WriteRegStr HKLM "${APP_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKLM "${APP_KEY}" "UninstallString" "$\"$INSTDIR\Uninstall.exe$\""
    WriteRegStr HKLM "${APP_KEY}" "QuietUninstallString" "$\"$INSTDIR\Uninstall.exe$\" /S"
    WriteRegDWORD HKLM "${APP_KEY}" "NoModify" 1
    WriteRegDWORD HKLM "${APP_KEY}" "NoRepair" 1
    WriteRegStr HKLM "Software\ADB Phone Explorer" "InstallDir" "$INSTDIR"

    ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
    IntFmt $0 "0x%08X" $0
    WriteRegDWORD HKLM "${APP_KEY}" "EstimatedSize" "$0"
SectionEnd

Section "Uninstall"
    Delete "$DESKTOP\${APP_NAME}.lnk"
    Delete "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk"
    Delete "$SMPROGRAMS\${APP_NAME}\Uninstall ${APP_NAME}.lnk"
    RMDir "$SMPROGRAMS\${APP_NAME}"

    DeleteRegKey HKLM "${APP_KEY}"
    DeleteRegKey HKLM "Software\ADB Phone Explorer"

    ; Remove the application files, then the folder itself.
    RMDir /r "$INSTDIR"
SectionEnd
