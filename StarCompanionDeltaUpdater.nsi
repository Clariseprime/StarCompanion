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

!define MUI_ICON "${__FILEDIR__}\Resources\FleetManagerIcon-v2.ico"
!ifndef APP_VERSION
  !define APP_VERSION "4.4.0"
!endif
!define PACKAGE_VERSION "${APP_VERSION}"
!define APP_ID "StarCompanion.Beta"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_ID}"
!ifndef APP_PAYLOAD
  !error "Use BuildDeltaUpdater.ps1 with an explicit verified payload directory."
!endif
!ifndef PATCH_MANIFEST
  !define PATCH_MANIFEST "${__FILEDIR__}\UpdaterPatchManifest.json"
!endif
!ifndef UPDATER_OUTPUT
  !define UPDATER_OUTPUT ".\starcompanion_delta.exe"
!endif

!system 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "${__FILEDIR__}\UpdaterPatchCheck.ps1" "${APP_PAYLOAD}" post "${PATCH_MANIFEST}"' = 0

Name "星伴 ${PACKAGE_VERSION} 内测更新包"
OutFile "${UPDATER_OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\星伴"
BrandingText "星伴 STAR CITIZEN COMPANION"
VIProductVersion "${APP_VERSION}.0"
VIAddVersionKey "ProductName" "星伴 ${PACKAGE_VERSION} 内测更新包"
VIAddVersionKey "FileDescription" "星伴内测版差异更新包"
VIAddVersionKey "LegalCopyright" "Copyright 2026 STAR CITIZEN COMPANION"
VIAddVersionKey "FileVersion" "${APP_VERSION}"
VIAddVersionKey "ProductVersion" "${APP_VERSION}"

Var RegisteredInstallDir
Var TargetCheck
Var CheckDirectory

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
  File "${__FILEDIR__}\UpdaterPatchCheck.ps1"
  File /oname=UpdaterPatchManifest.json "${PATCH_MANIFEST}"
  SetOutPath "$PLUGINSDIR\patch"
  File /oname=星伴.exe "${APP_PAYLOAD}\星伴.exe"
  File /oname=StarCitizenFleetManager.deps.json "${APP_PAYLOAD}\StarCitizenFleetManager.deps.json"
  File /oname=StarCitizenFleetManager.dll "${APP_PAYLOAD}\StarCitizenFleetManager.dll"
  File /oname=starcompanion.integrity "${APP_PAYLOAD}\starcompanion.integrity"
  SetOutPath "$PLUGINSDIR\patch\Resources\Notices"
  File "${APP_PAYLOAD}\Resources\Notices\Chromium-Dino-Attribution.txt"
  File "${APP_PAYLOAD}\Resources\Notices\Chromium-Dino-LICENSE.txt"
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
    MessageBox MB_ICONEXCLAMATION|MB_OK "星伴已登记在：$RegisteredInstallDir。为避免生成第二份程序，更新位置必须保持原目录。"
    Return
    registeredPathValid:
  ${EndIf}
  IfFileExists "$INSTDIR\星伴.exe" 0 targetInvalid
  IfFileExists "$INSTDIR\StarCitizenFleetManager.deps.json" 0 targetInvalid
  IfFileExists "$INSTDIR\StarCitizenFleetManager.dll" 0 targetInvalid
  IfFileExists "$INSTDIR\cryptolens.activate-token" 0 targetInvalid
  IfFileExists "$INSTDIR\starcompanion.integrity" 0 targetInvalid
  StrCpy $TargetCheck "1"
  Return
  targetInvalid:
  MessageBox MB_ICONEXCLAMATION|MB_OK "请选择星伴内测版目录。本更新包含4.3的全部差异更新内容，支持4.2.0完整安装版或此前4.3差异更新版。"
FunctionEnd

Function RunPatchCheck
  nsExec::ExecToStack '"$WINDIR\Sysnative\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$PLUGINSDIR\UpdaterPatchCheck.ps1" "$CheckDirectory" "$0" "$PLUGINSDIR\UpdaterPatchManifest.json"'
  Pop $0
  Pop $1
FunctionEnd

Section "Update changed beta files"
  StrCpy $CheckDirectory "$PLUGINSDIR\patch"
  StrCpy $0 "post"
  Call RunPatchCheck
  ${If} $0 != "0"
    MessageBox MB_ICONSTOP|MB_OK "更新包中的程序文件校验失败，未修改已安装的星伴。请重新获取更新包。"
    Abort
  ${EndIf}
  StrCpy $CheckDirectory "$INSTDIR"
  Call CheckTargetDirectory
  ${If} $TargetCheck != "1"
    Abort
  ${EndIf}

  StrCpy $0 "pre"
  Call RunPatchCheck
  ${If} $0 == "12"
    MessageBox MB_ICONINFORMATION|MB_OK "当前星伴已是本更新包对应的最新版本，无需重复更新。"
    Goto updateDone
  ${EndIf}
  ${If} $0 != "0"
    ${If} $0 == "10"
      MessageBox MB_ICONEXCLAMATION|MB_OK "检测到目标内测版仍在运行，请先正常关闭星伴后重试。更新程序不会强制结束进程。"
    ${ElseIf} $0 == "11"
      MessageBox MB_ICONSTOP|MB_OK "检测到的程序文件不属于支持的更新基线或已被改动，已停止更新。"
    ${Else}
      MessageBox MB_ICONSTOP|MB_OK "无法确认目标程序及授权状态，已停止更新。"
    ${EndIf}
    Abort
  ${EndIf}

  CreateDirectory "$PLUGINSDIR\backup"
  SetOutPath "$PLUGINSDIR\backup"
  ClearErrors
  CopyFiles /SILENT "$INSTDIR\星伴.exe" "$PLUGINSDIR\backup\"
  IfErrors updateBackupFailed
  CopyFiles /SILENT "$INSTDIR\StarCitizenFleetManager.deps.json" "$PLUGINSDIR\backup\"
  IfErrors updateBackupFailed
  CopyFiles /SILENT "$INSTDIR\StarCitizenFleetManager.dll" "$PLUGINSDIR\backup\"
  IfErrors updateBackupFailed
  CopyFiles /SILENT "$INSTDIR\starcompanion.integrity" "$PLUGINSDIR\backup\"
  IfErrors updateBackupFailed

  CreateDirectory "$PLUGINSDIR\backup\state"
  CreateDirectory "$PLUGINSDIR\backup\Resources\Notices"
  IfFileExists "$INSTDIR\update-complete.pending" 0 backupUpdateNoticeMissing
  CopyFiles /SILENT "$INSTDIR\update-complete.pending" "$PLUGINSDIR\backup\"
  IfErrors updateBackupFailed
  Goto backupUpdateNoticeDone
  backupUpdateNoticeMissing:
  FileOpen $1 "$PLUGINSDIR\backup\state\missing-update-notice" w
  IfErrors updateBackupFailed
  FileWrite $1 "1"
  FileClose $1
  backupUpdateNoticeDone:
  IfFileExists "$INSTDIR\Resources\Notices\Chromium-Dino-Attribution.txt" 0 backupAttributionMissing
  CopyFiles /SILENT "$INSTDIR\Resources\Notices\Chromium-Dino-Attribution.txt" "$PLUGINSDIR\backup\Resources\Notices\"
  IfErrors updateBackupFailed
  Goto backupAttributionDone
  backupAttributionMissing:
  FileOpen $1 "$PLUGINSDIR\backup\state\missing-attribution" w
  IfErrors updateBackupFailed
  FileWrite $1 "1"
  FileClose $1
  backupAttributionDone:
  IfFileExists "$INSTDIR\Resources\Notices\Chromium-Dino-LICENSE.txt" 0 backupLicenseMissing
  CopyFiles /SILENT "$INSTDIR\Resources\Notices\Chromium-Dino-LICENSE.txt" "$PLUGINSDIR\backup\Resources\Notices\"
  IfErrors updateBackupFailed
  Goto backupLicenseDone
  backupLicenseMissing:
  FileOpen $1 "$PLUGINSDIR\backup\state\missing-license" w
  IfErrors updateBackupFailed
  FileWrite $1 "1"
  FileClose $1
  backupLicenseDone:

  SetOutPath "$INSTDIR"
  ClearErrors
  CopyFiles /SILENT "$PLUGINSDIR\patch\*.*" "$INSTDIR\"
  IfErrors updateRollback
  CreateDirectory "$INSTDIR\Resources\Notices"
  SetOutPath "$INSTDIR\Resources\Notices"
  CopyFiles /SILENT "$PLUGINSDIR\patch\Resources\Notices\*.*" "$INSTDIR\Resources\Notices\"
  IfErrors updateRollback

  StrCpy $0 "post"
  Call RunPatchCheck
  ${If} $0 != "0"
    Goto updateRollback
  ${EndIf}

  ClearErrors
  FileOpen $1 "$INSTDIR\update-complete.pending" w
  IfErrors updateRollback
  FileClose $1
  IfErrors updateRollback

  MessageBox MB_ICONINFORMATION|MB_OK "星伴已更新至 ${APP_VERSION}。更新日志和设置页版本号已一并更新。"
  Goto updateDone

  updateRollback:
  SetOutPath "$INSTDIR"
  ClearErrors
  CopyFiles /SILENT "$PLUGINSDIR\backup\*.*" "$INSTDIR\"
  IfErrors updateRollbackFailed
  IfFileExists "$PLUGINSDIR\backup\state\missing-attribution" 0 restoreAttributionBackup
  Delete "$INSTDIR\Resources\Notices\Chromium-Dino-Attribution.txt"
  IfFileExists "$INSTDIR\Resources\Notices\Chromium-Dino-Attribution.txt" updateRollbackFailed
  Goto restoreAttributionDone
  restoreAttributionBackup:
  CopyFiles /SILENT "$PLUGINSDIR\backup\Resources\Notices\Chromium-Dino-Attribution.txt" "$INSTDIR\Resources\Notices\"
  IfErrors updateRollbackFailed
  restoreAttributionDone:
  IfFileExists "$PLUGINSDIR\backup\state\missing-license" 0 restoreLicenseBackup
  Delete "$INSTDIR\Resources\Notices\Chromium-Dino-LICENSE.txt"
  IfFileExists "$INSTDIR\Resources\Notices\Chromium-Dino-LICENSE.txt" updateRollbackFailed
  Goto restoreLicenseDone
  restoreLicenseBackup:
  CopyFiles /SILENT "$PLUGINSDIR\backup\Resources\Notices\Chromium-Dino-LICENSE.txt" "$INSTDIR\Resources\Notices\"
  IfErrors updateRollbackFailed
  restoreLicenseDone:
  IfFileExists "$PLUGINSDIR\backup\state\missing-update-notice" 0 restoreUpdateNoticeBackup
  Delete "$INSTDIR\update-complete.pending"
  IfFileExists "$INSTDIR\update-complete.pending" updateRollbackFailed
  Goto restoreUpdateNoticeDone
  restoreUpdateNoticeBackup:
  CopyFiles /SILENT "$PLUGINSDIR\backup\update-complete.pending" "$INSTDIR\"
  IfErrors updateRollbackFailed
  restoreUpdateNoticeDone:
  MessageBox MB_ICONSTOP|MB_OK "更新校验失败，已恢复更新前的程序文件。请保留数据并联系维护者。"
  Abort

  updateBackupFailed:
  MessageBox MB_ICONSTOP|MB_OK "无法安全备份即将替换的程序文件，未执行更新。"
  Abort

  updateRollbackFailed:
  MessageBox MB_ICONSTOP|MB_OK "更新和自动恢复都未成功。请不要启动星伴；原安装包仍保留在原处，可用于修复。"
  Abort

  updateDone:
  ${If} $RegisteredInstallDir != ""
    WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${APP_VERSION}"
  ${EndIf}
SectionEnd
