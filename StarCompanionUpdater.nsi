Unicode true
ManifestDPIAware true
RequestExecutionLevel user
SetCompressor /SOLID zlib
CRCCheck force
SetDatablockOptimize on
ShowInstDetails show

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"

!define APP_NAME "星伴"
!define APP_VERSION "4.2.0"
!define APP_ID "StarCompanion.Beta"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_ID}"
!define MUI_ICON "${__FILEDIR__}\Resources\FleetManagerIcon-v2.ico"
!define MUI_UNICON "${__FILEDIR__}\Resources\FleetManagerIcon-v2.ico"
!ifndef APP_PAYLOAD
  !define APP_PAYLOAD ".\dist\构建\4.2.0-ui-refresh\payload"
!endif
!ifndef UPDATER_OUTPUT
  !define UPDATER_OUTPUT ".\dist\构建\4.2.0-ui-refresh\星伴_4.2.0_内测更新包.exe"
!endif

Name "${APP_NAME} ${APP_VERSION} 内测版更新包"
OutFile "${UPDATER_OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\星伴"
BrandingText "星伴 STAR CITIZEN COMPANION"
VIProductVersion "4.2.0.0"
VIAddVersionKey "ProductName" "${APP_NAME} 内测版更新包"
VIAddVersionKey "FileDescription" "星伴内测版单文件更新包"
VIAddVersionKey "LegalCopyright" "Copyright 2026 STAR CITIZEN COMPANION"
VIAddVersionKey "FileVersion" "${APP_VERSION}"
VIAddVersionKey "ProductVersion" "${APP_VERSION}"

Var PayloadCheckDir
Var PayloadCheckFailure
Var TokenValid
Var TargetCheck
Var RegisteredInstallDir

!include "InstallerPayload.nsh"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Function .onInit
  ${IfNot} ${RunningX64}
    MessageBox MB_ICONSTOP|MB_OK "星伴内测版需要 64 位 Windows。"
    Abort
  ${EndIf}
  SetShellVarContext current
  ReadRegStr $RegisteredInstallDir HKCU "${UNINSTALL_KEY}" "InstallLocation"
  ${If} $RegisteredInstallDir != ""
    StrCpy $INSTDIR $RegisteredInstallDir
  ${EndIf}
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  File "${__FILEDIR__}\UpdaterCheckRunning.ps1"
  Call ExtractPreflightPayload
  StrCpy $PayloadCheckDir "$PLUGINSDIR\preflight"
  Call CheckPayload
  ${If} $TokenValid != "1"
    MessageBox MB_ICONSTOP|MB_OK "更新包内的程序文件不完整：$PayloadCheckFailure。"
    Abort
  ${EndIf}
FunctionEnd

Function .onVerifyInstDir
  Call CheckTargetDirectory
  ${If} $TargetCheck != "1"
    Abort
  ${EndIf}
FunctionEnd

Function CheckTargetDirectory
  StrCpy $TargetCheck "0"
  ${If} $RegisteredInstallDir != ""
    GetFullPathName $0 "$INSTDIR"
    GetFullPathName $1 "$RegisteredInstallDir"
    StrCmp $0 $1 registeredPathValid
    MessageBox MB_ICONEXCLAMATION|MB_OK "星伴已有登记目录：$RegisteredInstallDir。为避免生成第二份程序，更新位置必须保持原目录。"
    Return
    registeredPathValid:
  ${EndIf}
  IfFileExists "$INSTDIR\星伴.exe" 0 targetInvalid
  IfFileExists "$INSTDIR\StarCitizenFleetManager.dll" 0 targetInvalid
  IfFileExists "$INSTDIR\cryptolens.activate-token" 0 targetInvalid
  IfFileExists "$INSTDIR\starcompanion.integrity" 0 targetInvalid
  StrCpy $TargetCheck "1"
  Return
  targetInvalid:
  MessageBox MB_ICONEXCLAMATION|MB_OK "请选择现有的星伴 4.2.0 内测版目录。更新包不会新建安装目录，也不会更新未加密开发版。"
FunctionEnd

Function CheckAppClosed
  nsExec::ExecToStack '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$PLUGINSDIR\UpdaterCheckRunning.ps1" "$INSTDIR\星伴.exe"'
  Pop $0
  Pop $1
  ${If} $0 != "0"
    MessageBox MB_ICONEXCLAMATION|MB_OK "无法安全确认星伴是否已关闭，或目标版本仍在运行。请先关闭内测版后重试；更新程序不会强制关闭它。"
    Abort
  ${EndIf}
FunctionEnd

Section "Update beta files"
  Call CheckTargetDirectory
  ${If} $TargetCheck != "1"
    Abort
  ${EndIf}
  Call CheckAppClosed
  SetOutPath "$INSTDIR"
  ClearErrors
  File /r "${APP_PAYLOAD}\*.*"
  ${If} ${Errors}
    MessageBox MB_ICONSTOP|MB_OK "更新文件没有完整写入。请检查磁盘空间及安全软件拦截记录后重试。"
    Abort
  ${EndIf}
  StrCpy $PayloadCheckDir "$INSTDIR"
  Call CheckPayload
  ${If} $TokenValid != "1"
    MessageBox MB_ICONSTOP|MB_OK "更新后的程序文件检查未通过：$PayloadCheckFailure。请保留数据目录并联系星伴维护者。"
    Abort
  ${EndIf}
  MessageBox MB_ICONINFORMATION|MB_OK "星伴内测版已更新到 ${APP_VERSION}。用户数据、授权缓存和现有安装目录均已保留。"
SectionEnd
