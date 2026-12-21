; Tapeloop installer (NSIS 3). Built by build.sh.
Unicode true
!include "MUI2.nsh"

!ifndef VERSION
  !define VERSION "1.0.0"
!endif
!define APP "Tapeloop"
!define PORT "47811"
!define UNINST "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP}"
!define RUNKEY "Software\Microsoft\Windows\CurrentVersion\Run"

Name "${APP}"
OutFile "..\dist\${APP}-Setup.exe"
InstallDir "$PROGRAMFILES64\${APP}"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "${APP}"
VIAddVersionKey "FileDescription" "${APP} Setup"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "MIT License"

!define MUI_ICON "..\build\app.ico"
!define MUI_UNICON "..\build\app.ico"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_TITLE "Tapeloop ist installiert"
!define MUI_FINISHPAGE_TEXT "Nach dem Start öffnet sich die Kopplungsseite im Browser.$\r$\n$\r$\nWichtig: Tapeloop funktioniert nur, wenn das Netzwerk in Windows als $\"Privat$\" eingestellt ist, also zu Hause.$\r$\n$\r$\nIn Schul-, Uni-, Firmen- oder öffentlichen Netzen das Netzwerk bitte nicht auf $\"Privat$\" stellen: Dann wäre dein PC für andere in diesem Netz sichtbar."
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_TEXT "${APP} jetzt starten"
!define MUI_FINISHPAGE_RUN_FUNCTION StartApp

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "German"

Function StartApp
  ; via Explorer so the app runs without admin rights
  Exec '"$WINDIR\explorer.exe" "$INSTDIR\${APP}.exe"'
FunctionEnd

Section "${APP}" SecMain
  SectionIn RO
  nsExec::Exec 'taskkill /IM ${APP}.exe /F'
  Sleep 500
  SetOutPath "$INSTDIR"
  File "..\build\${APP}.exe"
  File "..\build\${APP}.exe.config"
  File /oname=LICENSE.txt "..\LICENSE"
  File /oname=THIRD-PARTY-NOTICES.txt "..\THIRD-PARTY-NOTICES.md"
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  ; Let the (non-admin) app listen on the port, and allow it in private/domain networks only.
  ; No program= filter: HttpListener traffic arrives via http.sys (System), not via the exe.
  nsExec::Exec 'netsh http delete urlacl url=http://+:${PORT}/'
  nsExec::Exec 'netsh http add urlacl url=http://+:${PORT}/ sddl=D:(A;;GX;;;WD)'
  nsExec::Exec 'netsh advfirewall firewall delete rule name="${APP}"'
  nsExec::Exec 'netsh advfirewall firewall add rule name="${APP}" dir=in action=allow protocol=TCP localport=${PORT} profile=private,domain enable=yes'

  CreateShortCut "$SMPROGRAMS\${APP}.lnk" "$INSTDIR\${APP}.exe"

  WriteRegStr HKLM "${UNINST}" "DisplayName" "${APP}"
  WriteRegStr HKLM "${UNINST}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKLM "${UNINST}" "Publisher" "mllsm66"
  WriteRegStr HKLM "${UNINST}" "DisplayIcon" "$INSTDIR\${APP}.exe"
  WriteRegStr HKLM "${UNINST}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKLM "${UNINST}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINST}" "NoRepair" 1
SectionEnd

Section "Mit Windows starten" SecAutostart
  WriteRegStr HKCU "${RUNKEY}" "${APP}" '"$INSTDIR\${APP}.exe" --autostart'
SectionEnd

Section "Uninstall"
  nsExec::Exec 'taskkill /IM ${APP}.exe /F'
  Sleep 500
  nsExec::Exec 'netsh http delete urlacl url=http://+:${PORT}/'
  nsExec::Exec 'netsh advfirewall firewall delete rule name="${APP}"'
  DeleteRegValue HKCU "${RUNKEY}" "${APP}"
  Delete "$SMPROGRAMS\${APP}.lnk"
  Delete "$INSTDIR\${APP}.exe"
  Delete "$INSTDIR\${APP}.exe.config"
  Delete "$INSTDIR\LICENSE.txt"
  Delete "$INSTDIR\THIRD-PARTY-NOTICES.txt"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  RMDir /r "$APPDATA\${APP}"
  DeleteRegKey HKLM "${UNINST}"
SectionEnd
