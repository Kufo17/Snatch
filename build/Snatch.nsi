Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor zlib
Name "Snatch"
OutFile "${SETUP_DEST}"
InstallDir "$LOCALAPPDATA\Programs\Snatch"
BrandingText "Snatch ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "Snatch"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "FileDescription" "Snatch Setup"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Copyright © 2026 Snatch contributors"

!include MUI2.nsh
!include WinVer.nsh
!include x64.nsh
!define UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall\Snatch"
!define RUN "Software\Microsoft\Windows\CurrentVersion\Run"
!define DATA "$LOCALAPPDATA\Snatch"
!define MUI_ICON "..\src\Snatch\Assets\Snatch.ico"
!define MUI_UNICON "..\src\Snatch\Assets\Snatch.ico"
!define MUI_ABORTWARNING
!define MUI_COMPONENTSPAGE_NODESC
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_RUN "$INSTDIR\Snatch.exe"
!define MUI_FINISHPAGE_RUN_PARAMETERS "--settings"
!define MUI_FINISHPAGE_TEXT "$(FinishText)"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "Ukrainian"
!insertmacro MUI_LANGUAGE "Spanish"

LangString Startup ${LANG_ENGLISH} "Start Snatch when I sign in to Windows"
LangString Startup ${LANG_UKRAINIAN} "Запускати Snatch під час входу у Windows"
LangString Startup ${LANG_SPANISH} "Iniciar Snatch al iniciar sesión en Windows"
LangString FinishText ${LANG_ENGLISH} "Snatch is installed for your account. The first launch requires internet access to download and verify the media tools (about 210 MB)."
LangString FinishText ${LANG_UKRAINIAN} "Snatch встановлено для вашого облікового запису. Під час першого запуску потрібен інтернет для завантаження й перевірки медіаінструментів (близько 210 МБ)."
LangString FinishText ${LANG_SPANISH} "Snatch se ha instalado para tu cuenta. La primera vez que lo abras, necesitarás conexión a internet para descargar y verificar las herramientas multimedia (unos 210 MB)."
LangString WindowsRequired ${LANG_ENGLISH} "Snatch requires Windows 10 or later on x64."
LangString WindowsRequired ${LANG_UKRAINIAN} "Для Snatch потрібна Windows 10 або новіша версія на x64."
LangString WindowsRequired ${LANG_SPANISH} "Snatch requiere Windows 10 o posterior para x64."
LangString ExitFirst ${LANG_ENGLISH} "Exit Snatch from the notification area, then retry."
LangString ExitFirst ${LANG_UKRAINIAN} "Вийдіть зі Snatch в області сповіщень і повторіть спробу."
LangString ExitFirst ${LANG_SPANISH} "Cierra Snatch desde el área de notificación y vuelve a intentarlo."

!macro RequireClosed
    checkRunning:
    ; Allow a user-initiated update to finish closing its original app instance.
    StrCpy $1 40
    ${Do}
        System::Call 'kernel32::OpenMutexW(i 0x00100000, i 0, w "Local\Snatch.Desktop.v1") p.r0'
        ${If} $0 == 0
            ${ExitDo}
        ${EndIf}
        System::Call 'kernel32::CloseHandle(p r0)'
        IntOp $1 $1 - 1
        Sleep 125
    ${LoopWhile} $1 > 0
    ${If} $0 != 0
        MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(ExitFirst)" /SD IDCANCEL IDRETRY checkRunning
        SetErrorLevel 2
        Quit
    ${EndIf}
!macroend

!macro RemoveStartup
    ReadRegStr $0 HKCU "${RUN}" "Snatch"
    ${If} $0 == '"$INSTDIR\Snatch.exe" --background'
        DeleteRegValue HKCU "${RUN}" "Snatch"
    ${EndIf}
!macroend

Section "Snatch" Required
    SectionIn RO
    !insertmacro RequireClosed
    SetOutPath "$INSTDIR"
    File /r "${APP_DIR}\*"
    WriteUninstaller "$INSTDIR\Uninstall.exe"
    CreateShortcut "$SMPROGRAMS\Snatch.lnk" "$INSTDIR\Snatch.exe" "--settings" "$INSTDIR\Snatch-Birch.ico" 0
    ; Tell Explorer about just these two items on an in-place upgrade.
    System::Call 'shell32::SHChangeNotify(i 0x2000, i 0x1005, w "$INSTDIR\Snatch.exe", p 0)'
    System::Call 'shell32::SHChangeNotify(i 0x2000, i 0x1005, w "$SMPROGRAMS\Snatch.lnk", p 0)'
    WriteRegStr HKCU "${UNINSTALL}" "DisplayName" "Snatch"
    WriteRegStr HKCU "${UNINSTALL}" "DisplayVersion" "${VERSION}"
    WriteRegStr HKCU "${UNINSTALL}" "DisplayIcon" "$INSTDIR\Snatch-Birch.ico"
    WriteRegStr HKCU "${UNINSTALL}" "Publisher" "Snatch contributors"
    WriteRegStr HKCU "${UNINSTALL}" "InstallLocation" "$INSTDIR"
    WriteRegStr HKCU "${UNINSTALL}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
    WriteRegStr HKCU "${UNINSTALL}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
    WriteRegDWORD HKCU "${UNINSTALL}" "EstimatedSize" ${SIZE_KB}
    WriteRegDWORD HKCU "${UNINSTALL}" "NoModify" 1
    WriteRegDWORD HKCU "${UNINSTALL}" "NoRepair" 1
    !insertmacro RemoveStartup
SectionEnd

Section "$(Startup)" StartupSection
    WriteRegStr HKCU "${RUN}" "Snatch" '"$INSTDIR\Snatch.exe" --background'
SectionEnd

Function .onInit
    ${IfNot} ${AtLeastWin10}
    ${OrIfNot} ${IsNativeAMD64}
        MessageBox MB_OK|MB_ICONSTOP "$(WindowsRequired)" /SD IDOK
        Abort
    ${EndIf}
    SetRegView 64
    SetShellVarContext current
    StrCpy $INSTDIR "$LOCALAPPDATA\Programs\Snatch"
    ReadRegStr $0 HKCU "${UNINSTALL}" "DisplayVersion"
    ${If} $0 != ""
        ReadRegStr $0 HKCU "${RUN}" "Snatch"
        ${If} $0 != '"$INSTDIR\Snatch.exe" --background'
            SectionSetFlags ${StartupSection} 0
        ${EndIf}
    ${EndIf}
FunctionEnd

Function un.onInit
    SetRegView 64
    SetShellVarContext current
    ${If} $INSTDIR != "$LOCALAPPDATA\Programs\Snatch"
        Abort
    ${EndIf}
FunctionEnd

Section "Uninstall"
    !insertmacro RequireClosed
    !insertmacro RemoveStartup
    DeleteRegKey HKCU "${UNINSTALL}"
    Delete "$SMPROGRAMS\Snatch.lnk"
    ; Delete only the files shipped in this build. Never recursively remove the chosen download folder.
    !include "${UNINSTALL_LIST}"
    Delete "$INSTDIR\Uninstall.exe"
    RMDir "$INSTDIR"

    ; Refuse to follow a directory junction when cleaning up the engine cache.
    System::Call 'kernel32::GetFileAttributesW(w "${DATA}") i.r0'
    IntOp $0 $0 & 0x400
    IntCmp $0 0 +2
    Goto cleanupDone
    Delete "${DATA}\events.log"
    Delete "${DATA}\events.previous.log"
    Delete "${DATA}\settings.json"
    Delete "${DATA}\settings.json.new"
    Delete "${DATA}\settings.json.bak"
    System::Call 'kernel32::GetFileAttributesW(w "${DATA}\updates") i.r0'
    IntOp $0 $0 & 0x400
    ${If} $0 == 0
        Delete "${DATA}\updates\check.json"
        Delete "${DATA}\updates\Snatch-Setup-x64.exe"
        RMDir "${DATA}\updates"
    ${EndIf}
    StrCpy $3 "${DATA}\engines"
    System::Call 'kernel32::GetFileAttributesW(w r3) i.r0'
    IntOp $0 $0 & 0x400
    IntCmp $0 0 +2
    Goto cleanupDone
    FindFirst $0 $1 "$3\*"
    ${DoWhile} $1 != ""
        StrLen $2 $1
        ${If} $2 == 32
            StrCpy $4 "$3\$1"
            System::Call 'kernel32::GetFileAttributesW(w r4) i.r2'
            IntOp $2 $2 & 0x400
            ${If} $2 == 0
            ${AndIf} ${FileExists} "$4\.snatch"
                Delete "$4\yt-dlp.exe"
                Delete "$4\gallery-dl.exe"
                Delete "$4\deno.exe"
                Delete "$4\ffmpeg.exe"
                Delete "$4\ffprobe.exe"
                Delete "$4\download.tmp"
                Delete "$4\.snatch"
                RMDir "$4"
            ${EndIf}
        ${EndIf}
        FindNext $0 $1
    ${Loop}
    FindClose $0
    Delete "$3\active.json"
    Delete "$3\previous.json"
    RMDir "$3"
    RMDir "${DATA}"
    cleanupDone:
SectionEnd
