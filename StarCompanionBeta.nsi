Unicode true
ManifestDPIAware true
RequestExecutionLevel user
SetCompressor /SOLID zlib
CRCCheck force
SetDatablockOptimize on
ShowInstDetails show
ShowUninstDetails show

!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"

!define APP_NAME "星伴"
!define APP_VERSION "4.2.0"
!define APP_PUBLISHER "STAR CITIZEN COMPANION"
!define APP_ID "StarCompanion.Beta"
!define MUI_ICON "${__FILEDIR__}\Resources\FleetManagerIcon-v2.ico"
!define MUI_UNICON "${__FILEDIR__}\Resources\FleetManagerIcon-v2.ico"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${APP_ID}"
!ifndef APP_PAYLOAD
  !define APP_PAYLOAD ".\dist\构建\4.2.0-close-fix\payload"
!endif
!ifndef INSTALLER_OUTPUT
  !define INSTALLER_OUTPUT ".\dist\安装包\星伴_4.2.0_内测安装包.exe"
!endif

Name "${APP_NAME} ${APP_VERSION} 内测版"
OutFile "${INSTALLER_OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\星伴"
InstallDirRegKey HKCU "${UNINSTALL_KEY}" "InstallLocation"
BrandingText "星伴 STAR CITIZEN COMPANION"
VIProductVersion "4.2.0.0"
VIAddVersionKey "ProductName" "${APP_NAME} 内测版"
VIAddVersionKey "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey "LegalCopyright" "Copyright 2026 STAR CITIZEN COMPANION"
VIAddVersionKey "FileDescription" "星伴当前用户安装程序"
VIAddVersionKey "FileVersion" "${APP_VERSION}"
VIAddVersionKey "ProductVersion" "${APP_VERSION}"

Var PreviousInstallDir
Var NetworkResult
Var TokenValid
Var PayloadCheckDir
Var PayloadCheckFailure
Var CheckLabel
Var DataPath
Var DataScope
Var CanDeleteUserData
Var KeepUserData
Var UninstallKeepCheckbox

!include "InstallerPayload.nsh"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
Page custom PreflightShow PreflightLeave
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\星伴.exe"
!define MUI_FINISHPAGE_RUN_TEXT "立即启动星伴并输入 CDK 激活"
!define MUI_FINISHPAGE_SHOWREADME
!define MUI_FINISHPAGE_SHOWREADME_TEXT "创建桌面快捷方式"
!define MUI_FINISHPAGE_SHOWREADME_FUNCTION CreateDesktopShortcut
!define MUI_FINISHPAGE_TEXT "星伴已安装到当前 Windows 用户。首次激活需要联网；授权将在星伴内完成。"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
UninstPage custom un.DataPageShow un.DataPageLeave
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"

Function .onInit
  ${IfNot} ${RunningX64}
    SetErrorLevel 1
    MessageBox MB_ICONSTOP|MB_OK "星伴内测版需要 64 位 Windows。"
    Abort
  ${EndIf}
  SetShellVarContext current
  ReadRegStr $PreviousInstallDir HKCU "${UNINSTALL_KEY}" "InstallLocation"
  InitPluginsDir
  Call ExtractPreflightPayload
  StrCpy $PayloadCheckDir "$PLUGINSDIR\preflight"
  Call CheckPayload
  ${If} $TokenValid != "1"
    SetErrorLevel 2
    MessageBox MB_ICONSTOP|MB_OK "无法解出完整的安装文件：$PayloadCheckFailure$\r$\n请检查临时目录空间及安全软件的拦截记录。" /SD IDOK
    Quit
  ${EndIf}
FunctionEnd

Function PreflightShow
  !insertmacro MUI_HEADER_TEXT "安装前检查" "检查包内文件及首次激活需要的联网环境。"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 0 100% 22u "安装前检查"
  Pop $1
  ${NSD_CreateLabel} 0 32u 100% 45u "星伴将安装到当前 Windows 用户目录。安装程序会检查完整程序文件、Cryptolens 激活文件以及 HTTPS 网络连接。"
  Pop $1
  ${NSD_CreateLabel} 0 86u 100% 36u "正在检查安装包和网络环境…"
  Pop $CheckLabel
  Call CheckPayload
  Call CheckNetwork
  ${If} $TokenValid == "1"
    ${If} $NetworkResult == "0"
      ${NSD_SetText} $CheckLabel "安装包完整，激活文件可用。Cryptolens HTTPS 已连接；现在可以继续安装。"
    ${Else}
      ${NSD_SetText} $CheckLabel "安装包完整，激活文件可用。暂时无法连接 Cryptolens；仍可继续安装，首次激活需要联网。"
    ${EndIf}
  ${Else}
    ${NSD_SetText} $CheckLabel "安装包检查未通过：$PayloadCheckFailure。请检查临时目录空间及安全软件的拦截记录。"
  ${EndIf}
  nsDialogs::Show
FunctionEnd

Function PreflightLeave
  ${If} $TokenValid != "1"
    MessageBox MB_ICONSTOP|MB_OK "安装包检查未通过：$PayloadCheckFailure。"
    Abort
  ${EndIf}
  ${If} $PreviousInstallDir != ""
    GetFullPathName $0 "$INSTDIR"
    GetFullPathName $1 "$PreviousInstallDir"
    StrCmp $0 $1 preflightSameInstallDirectory
      MessageBox MB_ICONEXCLAMATION|MB_OK "已检测到星伴安装在：$PreviousInstallDir$\r$\n为避免出现第二份星伴，请将安装位置设为该目录后继续。"
      Abort
    preflightSameInstallDirectory:
  ${EndIf}
  Call CheckNetwork
  ${If} $NetworkResult != "0"
    retryNetwork:
    MessageBox MB_ICONEXCLAMATION|MB_RETRYCANCEL "目前无法连接 Cryptolens。首次 CDK 激活需要联网。$\r$\n选择“重试”再次检查；选择“取消”仍继续安装，之后可在星伴内重试激活。" IDRETRY checkNetworkAgain IDCANCEL continueOffline
    Goto continueOffline
    checkNetworkAgain:
      Call CheckNetwork
      ${If} $NetworkResult != "0"
        Goto retryNetwork
      ${EndIf}
    continueOffline:
  ${EndIf}
FunctionEnd

Function CheckNetwork
  StrCpy $NetworkResult "1"
  FileOpen $0 "$PLUGINSDIR\check-network.ps1" w
  FileWrite $0 "$$ErrorActionPreference='Stop'; try { [Net.ServicePointManager]::SecurityProtocol=[Net.SecurityProtocolType]::Tls12; $$r=[Net.HttpWebRequest]::Create('https://api.cryptolens.io/'); $$r.Method='HEAD'; $$r.Timeout=7000; $$r.AllowAutoRedirect=$$false; $$x=$$r.GetResponse(); $$x.Close(); exit 0 } catch [Net.WebException] { if ($$_.Exception.Response -ne $$null) { exit 0 }; exit 2 } catch { exit 2 }"
  FileClose $0
  nsExec::ExecToStack '"$SYSDIR\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "$PLUGINSDIR\check-network.ps1"'
  Pop $0
  Pop $1
  StrCmp $0 "error" networkDone
  StrCmp $0 "0" 0 networkDone
  StrCpy $NetworkResult "0"
  networkDone:
FunctionEnd

Section "Install"
  SetShellVarContext current
  StrCpy $PayloadCheckDir "$PLUGINSDIR\preflight"
  Call CheckPayload
  ${If} $TokenValid != "1"
    SetErrorLevel 2
    MessageBox MB_ICONSTOP|MB_OK "安装文件检查失败：$PayloadCheckFailure。" /SD IDOK
    Abort
  ${EndIf}
  ${If} $PreviousInstallDir != ""
    GetFullPathName $0 "$INSTDIR"
    GetFullPathName $1 "$PreviousInstallDir"
    StrCmp $0 $1 sectionSameInstallDirectory
      SetErrorLevel 1
      MessageBox MB_ICONSTOP|MB_OK "已存在星伴安装。请使用原安装目录更新，避免出现第二份星伴。"
      Abort
    sectionSameInstallDirectory:
  ${EndIf}
  SetOutPath "$INSTDIR"
  ClearErrors
  File /r "${APP_PAYLOAD}\*.*"
  ${If} ${Errors}
    SetErrorLevel 3
    MessageBox MB_ICONSTOP|MB_OK "安装文件未能完整写入。请检查磁盘空间及安全软件拦截记录后重试。" /SD IDOK
    Abort
  ${EndIf}
  StrCpy $PayloadCheckDir "$INSTDIR"
  Call CheckPayload
  ${If} $TokenValid != "1"
    SetErrorLevel 3
    MessageBox MB_ICONSTOP|MB_OK "安装后的文件检查失败：$PayloadCheckFailure。" /SD IDOK
    Abort
  ${EndIf}
  WriteUninstaller "$INSTDIR\uninstall.exe"
  CreateDirectory "$SMPROGRAMS\星伴"
  CreateShortcut "$SMPROGRAMS\星伴\星伴.lnk" "$INSTDIR\星伴.exe" "" "$INSTDIR\星伴.exe" 0
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "星伴 内测版"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\星伴.exe"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '"$INSTDIR\uninstall.exe"'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "EstimatedSize" 218405
SectionEnd

Function CreateDesktopShortcut
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  CreateShortcut "$DESKTOP\星伴.lnk" "$INSTDIR\星伴.exe" "" "$INSTDIR\星伴.exe" 0
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DesktopShortcut" "$DESKTOP\星伴.lnk"
FunctionEnd

Function un.onInit
  SetShellVarContext current
FunctionEnd

Function un.DataPageShow
  SetShellVarContext current
  StrCpy $CanDeleteUserData "0"
  ReadINIStr $DataPath "$LOCALAPPDATA\StarCompanion\Beta\user-data-location.ini" "Location" "Directory"
  ${If} $DataPath == ""
    StrCpy $DataPath "$LOCALAPPDATA\StarCompanion\Beta\Data"
  ${EndIf}
  GetFullPathName $DataPath "$DataPath"
  StrCpy $DataScope "$LOCALAPPDATA\StarCompanion\Beta"
  StrLen $1 $DataScope
  StrCpy $2 $DataPath $1
  System::Call 'kernel32::lstrcmpiW(w "$2", w "$DataScope") i .r3'
  ${If} $3 == 0
    StrLen $1 $DataPath
    StrLen $2 $DataScope
    ${If} $1 > $2
      StrCpy $2 $DataPath 1 $2
      StrCmp $2 "\" 0 +2
        StrCpy $CanDeleteUserData "1"
    ${EndIf}
  ${EndIf}
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 0 100% 45u "选择是否删除星伴个人数据。默认保留舰队、地点、日志、设置、图片和解密密钥，之后重装时可继续使用。"
  Pop $1
  ${If} $CanDeleteUserData == "1"
    ${NSD_CreateLabel} 0 52u 100% 50u "当前数据目录：$DataPath$\r$\n授权缓存和设备码位于另一个目录，不会由此卸载程序删除。"
  ${Else}
    ${NSD_CreateLabel} 0 52u 100% 50u "当前数据目录：$DataPath$\r$\n该目录不在星伴专属数据位置内。为避免误删其他文件，卸载时会保留它；如需清理请在卸载后手动处理。"
  ${EndIf}
  Pop $1
  ${NSD_CreateCheckbox} 0 112u 100% 24u "保留星伴用户数据和数据密钥（推荐）"
  Pop $UninstallKeepCheckbox
  ${NSD_Check} $UninstallKeepCheckbox
  ${If} $CanDeleteUserData != "1"
    EnableWindow $UninstallKeepCheckbox 0
  ${EndIf}
  nsDialogs::Show
FunctionEnd

Function un.DataPageLeave
  ${NSD_GetState} $UninstallKeepCheckbox $KeepUserData
  ${If} $CanDeleteUserData == "1"
    ${If} $KeepUserData == ${BST_UNCHECKED}
      MessageBox MB_ICONEXCLAMATION|MB_YESNO "已选择删除用户数据目录：$DataPath$\r$\n此操作不可撤销。是否继续？" IDYES deleteConfirmed IDNO cancelDelete
      Abort
      cancelDelete:
        ${NSD_Check} $UninstallKeepCheckbox
        Abort
      deleteConfirmed:
    ${EndIf}
  ${EndIf}
FunctionEnd

Section "Uninstall"
  SetShellVarContext current
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "DesktopShortcut"
  StrCmp $0 "$DESKTOP\星伴.lnk" 0 +2
    Delete "$DESKTOP\星伴.lnk"
  Delete "$SMPROGRAMS\星伴\星伴.lnk"
  RMDir "$SMPROGRAMS\星伴"
  DeleteRegKey HKCU "${UNINSTALL_KEY}"
  ${If} $CanDeleteUserData == "1"
    ${If} $KeepUserData == ${BST_UNCHECKED}
      RMDir /r "$DataPath"
      Delete "$LOCALAPPDATA\StarCompanion\Beta\user-data-key.dpapi"
      Delete "$LOCALAPPDATA\StarCompanion\Beta\user-data-location.json"
      Delete "$LOCALAPPDATA\StarCompanion\Beta\user-data-location.ini"
      RMDir "$LOCALAPPDATA\StarCompanion\Beta"
    ${EndIf}
  ${EndIf}
  RMDir /r "$INSTDIR"
SectionEnd
