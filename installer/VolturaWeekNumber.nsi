Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"
!include "x64.nsh"
!ifndef VERSION
  !error "VERSION is required"
!endif
!ifndef PAYLOAD
  !error "PAYLOAD is required"
!endif
!ifndef OUTPUT
  !error "OUTPUT is required"
!endif
!ifndef VARIANT
  !define VARIANT "standard"
!endif
!define APP_NAME "Voltura WeekNumber"
!define APP_DIR "$LOCALAPPDATA\Programs\VolturaWeekNumber"
!define PUBLISHER "Voltura AB"
!define DEVELOPER "Joakim Skoglund"
!define PRODUCT_URL "https://weeknumber.voltura.se"
!define POSTAL_ADDRESS "Voltura AB, H${U+00E4}stholmsv${U+00E4}gen 33, SE-131 71 Nacka, Sweden"
!if "${VARIANT}" == "full"
  !define INSTALLER_FILE_SUFFIX "-full"
!else
  !define INSTALLER_FILE_SUFFIX ""
!endif
Name "${APP_NAME}"
OutFile "${OUTPUT}"
InstallDir "${APP_DIR}"
RequestExecutionLevel user
XPStyle on
ManifestDPIAware true
ManifestSupportedOS all
SetCompressor lzma
VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=1033 "CompanyName" "${PUBLISHER}"
VIAddVersionKey /LANG=1033 "FileDescription" "${APP_NAME} Installer"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "OriginalFilename" "VolturaWeekNumber-Setup-${VERSION}-win-x64${INSTALLER_FILE_SUFFIX}.exe"
VIAddVersionKey /LANG=1033 "InternalName" "VolturaWeekNumberSetup"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Copyright (c) 2026 ${PUBLISHER}"
VIAddVersionKey /LANG=1033 "Comments" "Developer: ${DEVELOPER}; Website: ${PRODUCT_URL}; Address: ${POSTAL_ADDRESS}"
!define MUI_ICON "..\apps\windows\Assets\App.ico"
!define MUI_WELCOMEFINISHPAGE_BITMAP "Assets\wizard.bmp"
!define MUI_WELCOMEFINISHPAGE_BITMAP_STRETCH "AspectFitHeight"
!define MUI_ABORTWARNING
; Unicode setup must offer every language, regardless of the Windows code page.
!define MUI_LANGDLL_ALLLANGUAGES
; Maintenance always installs in the per-user Programs folder, even when
; NSIS was started with a command-line directory override.
!define MUI_FINISHPAGE_RUN "${APP_DIR}\VolturaWeekNumber.exe"
!define MUI_FINISHPAGE_REBOOTLATER_DEFAULT
!define MUI_CUSTOMFUNCTION_GUIINIT VolturaUpdateGUIInit
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "..\LICENSE"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!include "languages.nsh"
Var AutoUpdate
Var PowerShell
Function .onInit
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/AUTOUPDATE" $1
  ${IfNot} ${Errors}
    StrCpy $AutoUpdate "1"
  ${EndIf}
  ; Update setup uses the Windows language without an easily hidden preliminary dialog.
  ${If} $AutoUpdate != "1"
    !insertmacro MUI_LANGDLL_DISPLAY
  ${EndIf}
  ${IfNot} ${RunningX64}
    Abort "$(RequiresX64)"
  ${EndIf}
  StrCpy $PowerShell "$WINDIR\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
  ; Use Windows modules even when setup inherits a PowerShell 7 environment.
  System::Call 'kernel32::SetEnvironmentVariableW(w "PSModulePath", w "$WINDIR\System32\WindowsPowerShell\v1.0\Modules") i.r0'
FunctionEnd
Function VolturaUpdateGUIInit
  ${If} $AutoUpdate == "1"
    ; Older installed versions may still have an always-on-top main window open.
    System::Call 'user32::SetWindowPos(p $HWNDPARENT, p -1, i 0, i 0, i 0, i 0, i 3)'
    BringToFront
  ${EndIf}
FunctionEnd
Section "Install"
  CreateDirectory "$LOCALAPPDATA\Voltura\WeekNumber"
  FileOpen $2 "$LOCALAPPDATA\Voltura\WeekNumber\setup.log" w
  FileClose $2
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "maintain.ps1"
  File "prepare-payload.ps1"
!if "${VARIANT}" == "standard"
  !ifndef RUNTIME_PATCH
    !error "RUNTIME_PATCH from the published runtimeconfig is required"
  !endif
  File "prerequisite.ps1"
  File "check-runtime.ps1"
  runtimeRetry:
  DetailPrint "$(CheckingRuntime)"
  StrCpy $3 ""
  IfSilent runtimeRun
  StrCpy $3 '-StatusHandle "$mui.InstFilesPage.Text" -ProgressHandle "$mui.InstFilesPage.ProgressBar" -DownloadText "$(DownloadingRuntime)" -VerifyText "$(VerifyingRuntime)" -InstallText "$(InstallingRuntime)"'
  runtimeRun:
  nsExec::ExecToStack '"$PowerShell" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PLUGINSDIR\prerequisite.ps1" -MinimumPatch ${RUNTIME_PATCH} $3'
  Pop $0
  Pop $1
  StrCmp $1 "" +2
  DetailPrint "$1"
  FileOpen $2 "$LOCALAPPDATA\Voltura\WeekNumber\setup.log" a
  FileSeek $2 0 END
  FileWrite $2 "$1$\r$\nExit: $0$\r$\n"
  FileClose $2
  ${If} $0 == 3010
    SetRebootFlag true
    SetErrorLevel 3010
  ${ElseIf} $0 != 0
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(RuntimeFailed)" /SD IDCANCEL IDRETRY runtimeRetry
    MessageBox MB_YESNO|MB_ICONQUESTION "$(OpenOffline)" /SD IDNO IDNO runtimeFailed
    ExecShell "open" "https://weeknumber.voltura.se/#download"
    runtimeFailed:
    SetErrorLevel 1
    Abort
  ${EndIf}
!endif
  SetOutPath "$PLUGINSDIR\payload"
  File /r "${PAYLOAD}\*"
  WriteUninstaller "$PLUGINSDIR\payload\Uninstall.exe"
  DetailPrint "$(InstallingApp)"
  ; The generated uninstaller is hashed after creation, before verified staging.
  nsExec::ExecToStack '"$PowerShell" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PLUGINSDIR\prepare-payload.ps1" -Payload "$PLUGINSDIR\payload"'
  Pop $0
  Pop $1
  StrCmp $1 "" +2
  DetailPrint "$1"
  FileOpen $2 "$LOCALAPPDATA\Voltura\WeekNumber\setup.log" a
  FileSeek $2 0 END
  FileWrite $2 "$1$\r$\nExit: $0$\r$\n"
  FileClose $2
  ${If} $0 != 0
    SetErrorLevel 1
    Abort "$(Failed)"
  ${EndIf}
  DetailPrint "$(InstallingApp)"
  nsExec::ExecToStack '"$PowerShell" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PLUGINSDIR\maintain.ps1" -Payload "$PLUGINSDIR\payload" -Variant "${VARIANT}" -SetupPath "$EXEPATH"'
  Pop $0
  Pop $1
  StrCmp $1 "" +2
  DetailPrint "$1"
  FileOpen $2 "$LOCALAPPDATA\Voltura\WeekNumber\setup.log" a
  FileSeek $2 0 END
  FileWrite $2 "$1$\r$\nExit: $0$\r$\n"
  FileClose $2
  ${If} $0 != 0
    MessageBox MB_ICONSTOP "$(Failed)" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
SectionEnd
Function un.onInit
  StrCpy $PowerShell "$WINDIR\Sysnative\WindowsPowerShell\v1.0\powershell.exe"
  System::Call 'kernel32::SetEnvironmentVariableW(w "PSModulePath", w "$WINDIR\System32\WindowsPowerShell\v1.0\Modules") i.r0'
FunctionEnd
Section "Uninstall"
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "maintain.ps1"
  StrCpy $1 ""
  MessageBox MB_YESNO|MB_DEFBUTTON2 "$(RemoveData)" /SD IDNO IDNO keepSettings
    StrCpy $1 "-RemoveSettings"
  keepSettings:
  nsExec::ExecToLog '"$PowerShell" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PLUGINSDIR\maintain.ps1" -Mode Uninstall $1'
  Pop $0
  ${If} $0 != 0
    MessageBox MB_ICONSTOP "$(Failed)" /SD IDOK
    SetErrorLevel 1
    Abort
  ${EndIf}
SectionEnd
