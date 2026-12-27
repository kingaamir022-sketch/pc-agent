; PC Agent installer (NSIS)
; Build: makensis /DVERSION=0.10.2 installer\pc-agent.nsi
; Expects publish\PcAgent.exe (single-file self-contained) at repo root.
; Per-user install (no admin needed): %LOCALAPPDATA%\Programs\PC Agent
; Update installs over the old version in place; user data in
; %LOCALAPPDATA%\PC Agent is never touched by the installer.

Unicode True
!include "MUI2.nsh"

!ifndef VERSION
  !define VERSION "0.10.2"
!endif

Name "PC Agent"
OutFile "..\PC-Agent-${VERSION}-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\PC Agent"
InstallDirRegKey HKCU "Software\PC Agent" "InstallDir"
RequestExecutionLevel user
SetCompressor lzma
BrandingText "PC Agent ${VERSION}"

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "PC Agent"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "CompanyName" "Muhammad Aamir"
VIAddVersionKey "FileDescription" "PC Agent — apne PC ka control"

!define MUI_ABORTWARNING
!define MUI_ICON "..\src\PcAgent.App\Assets\pc-agent.ico"
!define MUI_UNICON "..\src\PcAgent.App\Assets\pc-agent.ico"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\PcAgent.exe"
!define MUI_FINISHPAGE_RUN_TEXT "PC Agent abhi chalao"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Section "PC Agent" SecMain
  SetOutPath "$INSTDIR"
  ; Close a running copy so update can replace the EXE.
  nsExec::ExecToStack 'taskkill /IM PcAgent.exe /F'
  Sleep 500
  File "..\publish\PcAgent.exe"
  File "..\README.md"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  WriteRegStr HKCU "Software\PC Agent" "InstallDir" "$INSTDIR"
  WriteRegStr HKCU "Software\PC Agent" "Version" "${VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PC Agent" \
    "DisplayName" "PC Agent"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PC Agent" \
    "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PC Agent" \
    "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PC Agent" \
    "Publisher" "Muhammad Aamir"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PC Agent" \
    "DisplayIcon" "$INSTDIR\PcAgent.exe"
  CreateShortcut "$DESKTOP\PC Agent.lnk" "$INSTDIR\PcAgent.exe"
  CreateDirectory "$SMPROGRAMS\PC Agent"
  CreateShortcut "$SMPROGRAMS\PC Agent\PC Agent.lnk" "$INSTDIR\PcAgent.exe"
  CreateShortcut "$SMPROGRAMS\PC Agent\Uninstall.lnk" "$INSTDIR\Uninstall.exe"
SectionEnd

Section "Uninstall"
  nsExec::ExecToStack 'taskkill /IM PcAgent.exe /F'
  Sleep 500
  Delete "$INSTDIR\PcAgent.exe"
  Delete "$INSTDIR\README.md"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  Delete "$DESKTOP\PC Agent.lnk"
  Delete "$SMPROGRAMS\PC Agent\PC Agent.lnk"
  Delete "$SMPROGRAMS\PC Agent\Uninstall.lnk"
  RMDir "$SMPROGRAMS\PC Agent"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\PC Agent"
  DeleteRegKey HKCU "Software\PC Agent"
  ; NOTE: %LOCALAPPDATA%\PC Agent (pairing, settings, activity log) is kept
  ; on purpose so reinstall/update never loses pairing. User can delete it
  ; manually for a full reset.
SectionEnd
