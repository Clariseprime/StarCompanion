; APP_PAYLOAD is a compiler input only. Runtime checks always use extracted files.
!macro RequiredPayloadFiles ACTION
  !insertmacro ${ACTION} "" "星伴.exe"
  !insertmacro ${ACTION} "" "StarCitizenFleetManager.dll"
  !insertmacro ${ACTION} "" "StarCitizenFleetManager.deps.json"
  !insertmacro ${ACTION} "" "StarCitizenFleetManager.runtimeconfig.json"
  !insertmacro ${ACTION} "" "Cryptolens.Licensing.dll"
  !insertmacro ${ACTION} "" "SkiaSharp.dll"
  !insertmacro ${ACTION} "" "libSkiaSharp.dll"
  !insertmacro ${ACTION} "" "cryptolens.activate-token"
  !insertmacro ${ACTION} "" "starcompanion.integrity"
  !insertmacro ${ACTION} "" "hostfxr.dll"
  !insertmacro ${ACTION} "" "hostpolicy.dll"
  !insertmacro ${ACTION} "" "coreclr.dll"
  !insertmacro ${ACTION} "" "PresentationCore.dll"
  !insertmacro ${ACTION} "" "PresentationFramework.dll"
  !insertmacro ${ACTION} "" "WindowsBase.dll"
  !insertmacro ${ACTION} "\Resources\Fonts\Alibaba" "AlibabaPuHuiTi3-Regular.ttf"
  !insertmacro ${ACTION} "\Resources\Fonts\Alibaba" "AlibabaPuHuiTi3-Medium.ttf"
  !insertmacro ${ACTION} "\Resources\Fonts\Alibaba" "AlibabaPuHuiTi3-Bold.ttf"
  !insertmacro ${ACTION} "\Resources\Notices" "Cryptolens.Licensing-LICENSE.txt"
  !insertmacro ${ACTION} "\Resources\Notices" "SkiaSharp-LICENSE.txt"
  !insertmacro ${ACTION} "\Resources\Notices" "SkiaSharp-THIRD-PARTY-NOTICES.txt"
!macroend

!macro StagePayloadFile SUBDIR FILENAME
  SetOutPath "$PLUGINSDIR\preflight${SUBDIR}"
  File "${APP_PAYLOAD}${SUBDIR}\${FILENAME}"
!macroend

Function ExtractPreflightPayload
  !insertmacro RequiredPayloadFiles StagePayloadFile
FunctionEnd

!macro ValidatePayloadFile SUBDIR FILENAME
  StrCpy $PayloadCheckFailure "${FILENAME} 缺失、为空或无法读取"
  IfFileExists "$PayloadCheckDir${SUBDIR}\${FILENAME}" 0 payloadDone
  ClearErrors
  FileOpen $0 "$PayloadCheckDir${SUBDIR}\${FILENAME}" r
  IfErrors payloadDone
  FileSeek $0 0 END $1
  FileClose $0
  IfErrors payloadDone
  IntCmp $1 0 payloadDone payloadDone
!macroend

Function CheckPayload
  StrCpy $TokenValid "0"
  !insertmacro RequiredPayloadFiles ValidatePayloadFile
  StrCpy $PayloadCheckFailure ""
  StrCpy $TokenValid "1"
  payloadDone:
FunctionEnd
