; Lean Browser installer (NSIS). Per-user, no admin.
Unicode true
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "nsDialogs.nsh"
!include "x64.nsh"

!ifndef EDITION
  !define EDITION "Total"
!endif
!ifdef STAMP
  !define VTAG "${VER}-${STAMP}"
!else
  !define VTAG "${VER}"
!endif
!if "${EDITION}" == "Standard"
  !define APPNAME "Lean Browser"
  !define DIRNAME "Lean Browser"
  !define OUTNAME "LeanBrowser-Setup-${VTAG}.exe"
!else
  !define APPNAME "Lean Browser Total"
  !define DIRNAME "Lean Browser Total"
  !define OUTNAME "LeanBrowserTotal-Setup-${VTAG}.exe"
!endif
!define DATADIR "LeanBrowser"

Name "${APPNAME}"
OutFile "${OUTDIR}\${OUTNAME}"
InstallDir "$LOCALAPPDATA\Programs\${DIRNAME}"
RequestExecutionLevel user
SetCompressor /SOLID lzma
BrandingText "StandingInRed Studios"

!define MUI_ICON "${SRC}\lean-browser.ico"
!define MUI_UNICON "${SRC}\lean-browser.ico"
!define MUI_FINISHPAGE_RUN "$INSTDIR\LeanBrowser.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Launch ${APPNAME} now"

Var DesktopShortcut
Var RemoveData

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
Page custom DesktopPage
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
UninstPage custom un.DataPage un.DataPageLeave
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_OK|MB_ICONSTOP "${APPNAME} ${VER} is 64-bit and needs 64-bit Windows 10 or later."
    Abort
  ${EndIf}
FunctionEnd

Function DesktopPage
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateLabel} 0 0 100% 24u "A Start menu shortcut is always created."
  Pop $0
  ${NSD_CreateCheckbox} 0 30u 100% 12u "Create a desktop shortcut"
  Pop $DesktopShortcut
  ${NSD_Check} $DesktopShortcut
  nsDialogs::Show
FunctionEnd

!macro CloseRunning
  nsExec::ExecToLog 'taskkill /IM LeanBrowser.exe /IM LeanBrowser.IeHost.exe'
  Pop $0
  Sleep 3000
  nsExec::ExecToLog 'taskkill /F /IM LeanBrowser.exe /IM LeanBrowser.IeHost.exe /T'
  Pop $0
  Sleep 500
!macroend

Section "Install"
  !insertmacro CloseRunning
  ${If} ${FileExists} "$INSTDIR\LeanBrowser.exe"
    RMDir /r "$INSTDIR"
  ${EndIf}
  SetOutPath "$INSTDIR"
  File /r "${SRC}\*.*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateDirectory "$SMPROGRAMS\${APPNAME}"
  CreateShortcut "$SMPROGRAMS\${APPNAME}\${APPNAME}.lnk" "$INSTDIR\LeanBrowser.exe" "" "$INSTDIR\LeanBrowser.exe" 0
  CreateShortcut "$SMPROGRAMS\${APPNAME}\Uninstall ${APPNAME}.lnk" "$INSTDIR\Uninstall.exe"
  ${NSD_GetState} $DesktopShortcut $0
  ${If} $0 == ${BST_CHECKED}
    CreateShortcut "$DESKTOP\${APPNAME}.lnk" "$INSTDIR\LeanBrowser.exe" "" "$INSTDIR\LeanBrowser.exe" 0
  ${EndIf}
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${DIRNAME}" "DisplayName" "${APPNAME}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${DIRNAME}" "DisplayVersion" "${VER}"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${DIRNAME}" "Publisher" "StandingInRed Studios"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${DIRNAME}" "DisplayIcon" "$INSTDIR\LeanBrowser.exe"
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${DIRNAME}" "UninstallString" "$\"$INSTDIR\Uninstall.exe$\""
  WriteRegStr HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${DIRNAME}" "InstallLocation" "$INSTDIR"
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${DIRNAME}" "NoModify" 1
  WriteRegDWORD HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${DIRNAME}" "NoRepair" 1
SectionEnd

Function un.DataPage
  nsDialogs::Create 1018
  Pop $0
  ${NSD_CreateLabel} 0 0 100% 36u "Your settings, bookmarks, history and saved logins are in the LeanBrowser folder under Local AppData (shared by both editions)."
  Pop $0
  ${NSD_CreateCheckbox} 0 44u 100% 12u "Also remove this user data"
  Pop $RemoveData
  nsDialogs::Show
FunctionEnd
Function un.DataPageLeave
  ${NSD_GetState} $RemoveData $RemoveData
FunctionEnd

Section "Uninstall"
  !insertmacro CloseRunning
  RMDir /r "$INSTDIR"
  Delete "$SMPROGRAMS\${APPNAME}\${APPNAME}.lnk"
  Delete "$SMPROGRAMS\${APPNAME}\Uninstall ${APPNAME}.lnk"
  RMDir "$SMPROGRAMS\${APPNAME}"
  Delete "$DESKTOP\${APPNAME}.lnk"
  DeleteRegKey HKCU "Software\Microsoft\Windows\CurrentVersion\Uninstall\${DIRNAME}"
  ${If} $RemoveData == ${BST_CHECKED}
    RMDir /r "$LOCALAPPDATA\${DATADIR}"
  ${EndIf}
SectionEnd
