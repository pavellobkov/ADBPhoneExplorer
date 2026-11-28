; NSIS script of the Windows installer of ADB Phone Explorer.
;
; Built on Linux with makensis (packages nsis + nsis-common):
;   makensis -DVERSION=1.0.2 -DSOURCE_DIR=<published app> -DOUT_FILE=<setup.exe> installer.nsi
;
; The published application is self-contained (the .NET runtime is inside), so the installer
; only copies the files, creates shortcuts and registers the uninstaller.
;
; Upgrading: the package name, the registry key and the default folder are stable, so a newer
; setup.exe upgrades the installed version in place — the files of the previous version are
; removed first (no stale libraries), the shortcuts are rewritten and the single entry in
; "Apps & features" shows the new version.

Unicode true

!include "MUI2.nsh"
!include "x64.nsh"
!include "FileFunc.nsh"
!include "LogicLib.nsh"

!ifndef VERSION
  !define VERSION "1.0.0"
!endif

; Windows wants four numbers in the file version (a.b.c.d).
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

; Bitness of the build: 64-bit builds go to "Program Files", 32-bit ones to "Program Files (x86)".
!ifndef BITS
  !define BITS 64
!endif

!define APP_NAME "ADB Phone Explorer"
!define APP_EXE "ADBPhoneExplorer.exe"
!define APP_PUBLISHER "Pavel Lobkov"
!define APP_URL "https://github.com/pavellobkov/ADBPhoneExplorer"

; Two keys: the "Apps & features" entry and the remembered installation folder.
!define APP_UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\ADBPhoneExplorer"
!define APP_STATE_KEY "Software\ADBPhoneExplorer"

Name "${APP_NAME} ${VERSION}"
OutFile "${OUT_FILE}"

!if "${BITS}" == "32"
  InstallDir "$PROGRAMFILES32\ADB Phone Explorer"
!else
  InstallDir "$PROGRAMFILES64\ADB Phone Explorer"
!endif
InstallDirRegKey HKLM "${APP_STATE_KEY}" "InstallDir"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
BrandingText "${APP_NAME} ${VERSION} (${BITS}-bit)"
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

LangString AppRunning ${LANG_ENGLISH} \
    "${APP_NAME} is running. Close it and press OK to continue with the installation."
LangString AppRunning ${LANG_RUSSIAN} \
    "${APP_NAME} запущен. Закройте его и нажмите «ОК», чтобы продолжить установку."
LangString UpgradeNotice ${LANG_ENGLISH} \
    "${APP_NAME} is already installed.$\r$\n$\r$\nInstalled version: $0$\r$\nNew version: ${VERSION}$\r$\n$\r$\nThe installed version will be replaced, the settings are kept. Continue?"
LangString UpgradeNotice ${LANG_RUSSIAN} \
    "${APP_NAME} уже установлен.$\r$\n$\r$\nУстановленная версия: $0$\r$\nНовая версия: ${VERSION}$\r$\n$\r$\nПредыдущая версия будет заменена, настройки сохранятся. Продолжить?"

; ------------------------------------------------------------------ helpers --

; A running executable cannot be replaced: ask the user to close the application.
!macro EnsureAppNotRunning
    ${If} ${FileExists} "$INSTDIR\${APP_EXE}"
        ClearErrors
        FileOpen $0 "$INSTDIR\${APP_EXE}" a
        ${If} ${Errors}
            MessageBox MB_OKCANCEL|MB_ICONEXCLAMATION "$(AppRunning)" /SD IDOK IDOK +2
            Abort
        ${Else}
            FileClose $0
        ${EndIf}
    ${EndIf}
!macroend

Function .onInit
    ; Read the version of the previous installation (empty on a fresh install).
    ReadRegStr $0 HKLM "${APP_UNINSTALL_KEY}" "DisplayVersion"
    ${If} $0 != ""
        MessageBox MB_OKCANCEL|MB_ICONINFORMATION "$(UpgradeNotice)" /SD IDOK IDOK +2
        Abort
    ${EndIf}
FunctionEnd

; ------------------------------------------------------------------ install --

Section "Application" SecApp
    SectionIn RO

    !if "${BITS}" == "32"
        SetRegView 32
    !else
        SetRegView 64
    !endif

    ; The folder of the previous installation (the user may have changed it earlier).
    ReadRegStr $1 HKLM "${APP_STATE_KEY}" "InstallDir"
    ${If} $1 != ""
        StrCpy $INSTDIR $1
    ${EndIf}

    !insertmacro EnsureAppNotRunning

    ; Remove the files of the previous version, so obsolete libraries do not stay behind.
    ; The settings and backups live in %APPDATA% and are untouched.
    ${If} ${FileExists} "$INSTDIR\Uninstall.exe"
        DetailPrint "Upgrading the previous version in $INSTDIR"
        RMDir /r "$INSTDIR"
    ${EndIf}

    SetOutPath "$INSTDIR"
    SetOverwrite on

    ; The published build: executable, libraries, runtime.
    File /r "${SOURCE_DIR}\*.*"

    ; Shortcuts: Start menu and desktop.
    CreateDirectory "$SMPROGRAMS\${APP_NAME}"
    CreateShortcut "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0
    CreateShortcut "$SMPROGRAMS\${APP_NAME}\Uninstall ${APP_NAME}.lnk" "$INSTDIR\Uninstall.exe"
    CreateShortcut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\${APP_EXE}" 0

    ; Uninstaller and the "Apps & features" entry (rewritten on every upgrade).
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    DeleteRegKey HKLM "${APP_UNINSTALL_KEY}"
    WriteRegStr HKLM "${APP_UNINSTALL_KEY}" "DisplayName" "${APP_NAME}"
    WriteRegStr HKLM "${APP_UNINSTALL_KEY}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKLM "${APP_UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\${APP_EXE}"
    WriteRegStr HKLM "${APP_UNINSTALL_KEY}" "Publisher" "${APP_PUBLISHER}"
    WriteRegStr HKLM "${APP_UNINSTALL_KEY}" "URLInfoAbout" "${APP_URL}"
    WriteRegStr HKLM "${APP_UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKLM "${APP_UNINSTALL_KEY}" "UninstallString" "$\"$INSTDIR\Uninstall.exe$\""
    WriteRegStr HKLM "${APP_UNINSTALL_KEY}" "QuietUninstallString" "$\"$INSTDIR\Uninstall.exe$\" /S"
    WriteRegDWORD HKLM "${APP_UNINSTALL_KEY}" "NoModify" 1
    WriteRegDWORD HKLM "${APP_UNINSTALL_KEY}" "NoRepair" 1
    WriteRegStr HKLM "${APP_STATE_KEY}" "InstallDir" "$INSTDIR"
    WriteRegStr HKLM "${APP_STATE_KEY}" "Version" "${VERSION}"

    ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
    IntFmt $0 "0x%08X" $0
    WriteRegDWORD HKLM "${APP_UNINSTALL_KEY}" "EstimatedSize" "$0"
SectionEnd

Section "Uninstall"
    !if "${BITS}" == "32"
        SetRegView 32
    !else
        SetRegView 64
    !endif

    !insertmacro EnsureAppNotRunning

    Delete "$DESKTOP\${APP_NAME}.lnk"
    Delete "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk"
    Delete "$SMPROGRAMS\${APP_NAME}\Uninstall ${APP_NAME}.lnk"
    RMDir "$SMPROGRAMS\${APP_NAME}"

    DeleteRegKey HKLM "${APP_UNINSTALL_KEY}"
    DeleteRegKey HKLM "${APP_STATE_KEY}"

    ; Remove the application files, then the folder itself.
    RMDir /r "$INSTDIR"
SectionEnd
