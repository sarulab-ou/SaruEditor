# -*- coding: utf-8 -*-
; Initial installation only. In-app updates replace the verified ZIP payload;
; neither the application nor its updater invokes this installer.
Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID zlib
SetDatablockOptimize on

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "WordFunc.nsh"

!ifndef APP_VERSION
  !define APP_VERSION "0.1.0"
!endif
!ifndef PRODUCT_NAME
  !define PRODUCT_NAME "SaruEditor"
!endif
!ifndef PAYLOAD_DIR
  !error "PAYLOAD_DIR must identify the verified portable payload directory."
!endif
!ifndef SETUP_EXE
  !error "SETUP_EXE must identify the output installer filename."
!endif

; These paths are read by makensis on the build host.
!ifdef NSIS_WIN32_MAKENSIS
  !define PAYLOAD_PATH "${PAYLOAD_DIR}\"
!else
  !define PAYLOAD_PATH "${PAYLOAD_DIR}/"
!endif

!define PRODUCT_KEY "Software\${PRODUCT_NAME}"
!define UNINSTALL_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\${PRODUCT_NAME}"

Name "${PRODUCT_NAME} ${APP_VERSION}"
OutFile "${SETUP_EXE}"
InstallDir "$LOCALAPPDATA\Programs\${PRODUCT_NAME}"
BrandingText "${PRODUCT_NAME}"
VIProductVersion "${APP_VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "${PRODUCT_NAME}"
VIAddVersionKey /LANG=1033 "ProductVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=1033 "FileVersion" "${APP_VERSION}.0"
VIAddVersionKey /LANG=1033 "FileDescription" "${PRODUCT_NAME} per-user installer"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Copyright (c) saru2017"
ShowInstDetails show
ShowUninstDetails show

!define MUI_WELCOMEPAGE_TITLE "${PRODUCT_NAME} ${APP_VERSION}"
!define MUI_CUSTOMFUNCTION_ABORT HandleUserAbort
!define MUI_CUSTOMFUNCTION_UNABORT un.HandleUserAbort
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_LICENSE "${PAYLOAD_PATH}LICENSE"
; The per-user destination is fixed in the UI. NSIS /D= can select an isolated
; directory for deployment tests. No file associations or desktop shortcut.
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_NOAUTOCLOSE
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH
!insertmacro MUI_LANGUAGE "Japanese"
!insertmacro MUI_LANGUAGE "English"

LangString NeedX64 ${LANG_JAPANESE} "このアプリは Windows x64 用です。"
LangString NeedX64 ${LANG_ENGLISH} "This application requires 64-bit Windows."
LangString InstallSection ${LANG_JAPANESE} "${PRODUCT_NAME} をインストール"
LangString InstallSection ${LANG_ENGLISH} "Install ${PRODUCT_NAME}"
LangString CannotCreateDirectory ${LANG_JAPANESE} "インストール先を作成できません。書き込み権限と空き容量を確認してください。"
LangString CannotCreateDirectory ${LANG_ENGLISH} "Cannot create the installation directory. Check permissions and free disk space."
LangString DifferentInstallFolder ${LANG_JAPANESE} "別のフォルダーの ${PRODUCT_NAME} がアプリ一覧に登録されています。登録された場所で操作してください。ファイルは変更されていません。"
LangString DifferentInstallFolder ${LANG_ENGLISH} "${PRODUCT_NAME} is registered in a different directory. Use the registered location. No application files have been changed."
LangString UpdateInProgress ${LANG_JAPANESE} "アプリの更新、インストール、またはアンインストールが実行中です。完了してからやり直してください。"
LangString UpdateInProgress ${LANG_ENGLISH} "An update, installation, or uninstallation is in progress. Wait for it to finish and try again."
LangString FileInUse ${LANG_JAPANESE} "アプリが起動中、またはファイルに書き込めません。${PRODUCT_NAME} のすべてのウィンドウを閉じてからやり直してください。ファイルは変更されていません。"
LangString FileInUse ${LANG_ENGLISH} "The application is running or a file is not writable. Close all ${PRODUCT_NAME} windows and try again. No application files have been changed."
LangString InvalidInstalledVersion ${LANG_JAPANESE} "既存アプリのバージョンを確認できないため、上書きを中止しました。"
LangString InvalidInstalledVersion ${LANG_ENGLISH} "The existing application's version could not be verified. Installation has been stopped."
LangString DowngradeBlocked ${LANG_JAPANESE} "新しいバージョンが既にインストールされています。古いバージョンへの上書きはできません。"
LangString DowngradeBlocked ${LANG_ENGLISH} "A newer version is already installed. Installing an older version is not permitted."
LangString StageFailed ${LANG_JAPANESE} "インストールファイルを準備できませんでした。空き容量と書き込み権限を確認してください。"
LangString StageFailed ${LANG_ENGLISH} "The installation files could not be prepared. Check free disk space and write permissions."
LangString BackupFailed ${LANG_JAPANESE} "既存ファイルを退避できないため、インストールを中止しました。既存のアプリは変更されていません。"
LangString BackupFailed ${LANG_ENGLISH} "The existing files could not be backed up. Installation has been stopped without changing the application."
LangString CopyFailed ${LANG_JAPANESE} "インストールに失敗しました。退避した既存ファイルを元に戻しました。"
LangString CopyFailed ${LANG_ENGLISH} "Installation failed. The previous files have been restored."
LangString RollbackFailed ${LANG_JAPANESE} "インストールと既存ファイルの復元に失敗しました。ログの退避先を確認してください。"
LangString RollbackFailed ${LANG_ENGLISH} "Installation and restoration of the previous files failed. Check the backup path in the installation log."
LangString RegisterFailed ${LANG_JAPANESE} "アプリのファイルは配置しましたが、スタートメニューまたはアプリ一覧への登録に失敗しました。インストーラーを再実行してください。"
LangString RegisterFailed ${LANG_ENGLISH} "The application files were installed, but registration in the Start menu or installed apps failed. Run the installer again."
LangString UninstallFailed ${LANG_JAPANESE} "一部のアプリファイルを削除できませんでした。アプリを終了してからアンインストーラーを再実行してください。"
LangString UninstallFailed ${LANG_ENGLISH} "Some application files could not be removed. Close the application and run the uninstaller again."

Var UpdateLockHandle
Var FailureMessage
Var CreatedInstallDirectory
Var InstalledVersion
Var ProbePath
Var HadMain
Var HadUpdater
Var HadLicense
Var HadNotices
Var HadManifest
Var HadUninstaller
Var RestoreFailed
Var OwnRegistration

; Prefix makes the same lock/probe/failure logic available to the uninstaller.
!macro SharedFunctions PREFIX
Function ${PREFIX}ReleaseLock
  ${If} $UpdateLockHandle != ""
  ${AndIf} $UpdateLockHandle != "-1"
  ${AndIf} $UpdateLockHandle != "0"
    System::Call 'kernel32::CloseHandle(p $UpdateLockHandle)'
    StrCpy $UpdateLockHandle ""
  ${EndIf}
FunctionEnd

Function ${PREFIX}Fail
  DetailPrint "$FailureMessage"
  IfSilent +2 0
    MessageBox MB_OK|MB_ICONSTOP "$FailureMessage"
  Call ${PREFIX}ReleaseLock
  ${If} $CreatedInstallDirectory == "1"
    Delete "$INSTDIR\.sarueditor-update.lock"
    RMDir "$INSTDIR"
  ${EndIf}
  SetErrorLevel 2
  Quit
FunctionEnd

Function ${PREFIX}AcquireLock
  ; FileShare.None and OPEN_ALWAYS match UpdateTransaction's lock exactly.
  ; The handle remains open throughout all writes / deletes and registration.
  System::Call 'kernel32::CreateFileW(w "$INSTDIR\.sarueditor-update.lock", i 0xC0000000, i 0, p 0, i 4, i 0x80, p 0) p .r0'
  StrCpy $UpdateLockHandle $0
  ${If} $UpdateLockHandle == "-1"
    StrCpy $FailureMessage "$(UpdateInProgress)"
    Call ${PREFIX}Fail
  ${EndIf}
FunctionEnd

Function ${PREFIX}ProbeWritable
  IfFileExists "$ProbePath" 0 probe_done
  ; OPEN_EXISTING never creates, truncates, or writes to the target. Windows
  ; denies a writable open when the executable is mapped into a running process.
  System::Call 'kernel32::CreateFileW(w "$ProbePath", i 0x40000000, i 7, p 0, i 3, i 0x80, p 0) p .r0'
  ${If} $0 == "-1"
    StrCpy $FailureMessage "$(FileInUse)"
    Call ${PREFIX}Fail
  ${EndIf}
  System::Call 'kernel32::CloseHandle(p r0)'
  probe_done:
FunctionEnd
!macroend
!insertmacro SharedFunctions ""
!insertmacro SharedFunctions "un."

Function .onInit
  SetShellVarContext current
  SetRegView 64
  StrCpy $UpdateLockHandle ""
  StrCpy $CreatedInstallDirectory "0"
  ${IfNot} ${RunningX64}
    StrCpy $FailureMessage "$(NeedX64)"
    Call Fail
  ${EndIf}
  ; Use a separate output variable. NSIS can clear it when the path is new.
  GetFullPathName $1 "$INSTDIR"
  ${If} $1 != ""
    StrCpy $INSTDIR $1
  ${EndIf}
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
  ${If} $0 != ""
    ${If} $0 != $INSTDIR
      StrCpy $FailureMessage "$(DifferentInstallFolder)"
      Call Fail
    ${EndIf}
  ${EndIf}
FunctionEnd

Function HandleUserAbort
  Call ReleaseLock
  SetErrorLevel 1
FunctionEnd
Function .onGUIEnd
  Call ReleaseLock
FunctionEnd
Function .onInstFailed
  Call ReleaseLock
  SetErrorLevel 2
FunctionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  StrCpy $UpdateLockHandle ""
  StrCpy $CreatedInstallDirectory "0"
  ReadRegDWORD $0 HKCU "${PRODUCT_KEY}" "InstallerLanguage"
  ${IfNot} ${Errors}
    StrCpy $LANGUAGE $0
  ${EndIf}
  StrCpy $OwnRegistration "0"
  GetFullPathName $1 "$INSTDIR"
  ${If} $1 != ""
    StrCpy $INSTDIR $1
  ${EndIf}
  ReadRegStr $0 HKCU "${UNINSTALL_KEY}" "InstallLocation"
  ${If} $0 != ""
    ${If} $0 != $INSTDIR
      StrCpy $FailureMessage "$(DifferentInstallFolder)"
      Call un.Fail
    ${EndIf}
    StrCpy $OwnRegistration "1"
  ${EndIf}
FunctionEnd
Function un.HandleUserAbort
  Call un.ReleaseLock
  SetErrorLevel 1
FunctionEnd
Function un.onGUIEnd
  Call un.ReleaseLock
FunctionEnd
Function un.onUninstFailed
  Call un.ReleaseLock
  SetErrorLevel 2
FunctionEnd

Function CheckInstalledVersion
  IfFileExists "$INSTDIR\SaruEditor.exe" 0 version_done
  ClearErrors
  GetDLLVersion "$INSTDIR\SaruEditor.exe" $0 $1
  ${If} ${Errors}
    StrCpy $FailureMessage "$(InvalidInstalledVersion)"
    Call Fail
  ${EndIf}
  IntOp $2 $0 >> 16
  IntOp $2 $2 & 0xFFFF
  IntOp $3 $0 & 0xFFFF
  IntOp $4 $1 >> 16
  IntOp $4 $4 & 0xFFFF
  IntOp $5 $1 & 0xFFFF
  StrCpy $InstalledVersion "$2.$3.$4.$5"
  ${VersionCompare} "$InstalledVersion" "${APP_VERSION}.0" $0
  ${If} $0 == "1"
    StrCpy $FailureMessage "$(DowngradeBlocked)"
    Call Fail
  ${EndIf}
  version_done:
FunctionEnd

!macro ProbeFile PREFIX NAME
  StrCpy $ProbePath "$INSTDIR\${NAME}"
  Call ${PREFIX}ProbeWritable
!macroend

!macro BackupFile NAME PRESENT
  StrCpy ${PRESENT} "0"
  ${If} ${FileExists} "$INSTDIR\${NAME}"
    System::Call 'kernel32::CopyFileW(w "$INSTDIR\${NAME}", w "$PLUGINSDIR\backup\${NAME}", i 0) i .r0'
    ${If} $0 == 0
      StrCpy $FailureMessage "$(BackupFailed)"
      Call Fail
    ${EndIf}
    StrCpy ${PRESENT} "1"
  ${EndIf}
!macroend

!macro InstallFile NAME
  System::Call 'kernel32::CopyFileW(w "$PLUGINSDIR\payload\${NAME}", w "$INSTDIR\${NAME}", i 0) i .r0'
  ${If} $0 == 0
    Goto install_rollback
  ${EndIf}
!macroend

!macro RestoreFile NAME PRESENT
  ${If} ${PRESENT} == "1"
    System::Call 'kernel32::CopyFileW(w "$PLUGINSDIR\backup\${NAME}", w "$INSTDIR\${NAME}", i 0) i .r0'
    ${If} $0 == 0
      StrCpy $RestoreFailed "1"
    ${EndIf}
  ${Else}
    ClearErrors
    Delete "$INSTDIR\${NAME}"
    ${If} ${Errors}
      StrCpy $RestoreFailed "1"
    ${EndIf}
  ${EndIf}
!macroend

Section "$(InstallSection)" SecMain
  SectionIn RO
  InitPluginsDir
  SetOutPath "$PLUGINSDIR\payload"
  ClearErrors
  File /oname=SaruEditor.exe "${PAYLOAD_PATH}SaruEditor.exe"
  File /oname=SaruEditor.Updater.exe "${PAYLOAD_PATH}SaruEditor.Updater.exe"
  File /oname=LICENSE "${PAYLOAD_PATH}LICENSE"
  File /oname=third-party-licenses.txt "${PAYLOAD_PATH}third-party-licenses.txt"
  File /oname=update.json "${PAYLOAD_PATH}update.json"
  ${If} ${Errors}
    StrCpy $FailureMessage "$(StageFailed)"
    Call Fail
  ${EndIf}

  IfFileExists "$INSTDIR\*.*" install_dir_exists 0
  StrCpy $CreatedInstallDirectory "1"
  install_dir_exists:
  ClearErrors
  CreateDirectory "$INSTDIR"
  ${If} ${Errors}
    StrCpy $FailureMessage "$(CannotCreateDirectory)"
    Call Fail
  ${EndIf}
  Call AcquireLock
  !insertmacro ProbeFile "" "SaruEditor.exe"
  !insertmacro ProbeFile "" "SaruEditor.Updater.exe"
  !insertmacro ProbeFile "" "LICENSE"
  !insertmacro ProbeFile "" "third-party-licenses.txt"
  !insertmacro ProbeFile "" "update.json"
  !insertmacro ProbeFile "" "Uninstall.exe"
  Call CheckInstalledVersion

  CreateDirectory "$PLUGINSDIR\backup"
  !insertmacro BackupFile "SaruEditor.exe" $HadMain
  !insertmacro BackupFile "SaruEditor.Updater.exe" $HadUpdater
  !insertmacro BackupFile "LICENSE" $HadLicense
  !insertmacro BackupFile "third-party-licenses.txt" $HadNotices
  !insertmacro BackupFile "update.json" $HadManifest
  !insertmacro BackupFile "Uninstall.exe" $HadUninstaller

  !insertmacro InstallFile "SaruEditor.exe"
  !insertmacro InstallFile "SaruEditor.Updater.exe"
  !insertmacro InstallFile "LICENSE"
  !insertmacro InstallFile "third-party-licenses.txt"
  !insertmacro InstallFile "update.json"
  ClearErrors
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  ${If} ${Errors}
    Goto install_rollback
  ${EndIf}

  SetOutPath "$INSTDIR"
  ClearErrors
  CreateDirectory "$SMPROGRAMS\${PRODUCT_NAME}"
  CreateShortcut "$SMPROGRAMS\${PRODUCT_NAME}\${PRODUCT_NAME}.lnk" "$INSTDIR\SaruEditor.exe" "" "$INSTDIR\SaruEditor.exe" 0
  WriteRegStr HKCU "${PRODUCT_KEY}" "InstallDir" "$INSTDIR"
  WriteRegDWORD HKCU "${PRODUCT_KEY}" "InstallerLanguage" $LANGUAGE
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayName" "${PRODUCT_NAME}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "Publisher" "sarulab-ou"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "DisplayIcon" "$INSTDIR\SaruEditor.exe,0"
  WriteRegStr HKCU "${UNINSTALL_KEY}" "UninstallString" '$\"$INSTDIR\Uninstall.exe$\"'
  WriteRegStr HKCU "${UNINSTALL_KEY}" "QuietUninstallString" '$\"$INSTDIR\Uninstall.exe$\" /S'
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_KEY}" "NoRepair" 1
  ${If} ${Errors}
    StrCpy $FailureMessage "$(RegisterFailed)"
    Call Fail
  ${EndIf}
  Call ReleaseLock
  Delete "$INSTDIR\.sarueditor-update.lock"
  SetErrorLevel 0
  Goto install_done

  install_rollback:
  StrCpy $RestoreFailed "0"
  !insertmacro RestoreFile "SaruEditor.exe" $HadMain
  !insertmacro RestoreFile "SaruEditor.Updater.exe" $HadUpdater
  !insertmacro RestoreFile "LICENSE" $HadLicense
  !insertmacro RestoreFile "third-party-licenses.txt" $HadNotices
  !insertmacro RestoreFile "update.json" $HadManifest
  !insertmacro RestoreFile "Uninstall.exe" $HadUninstaller
  StrCpy $FailureMessage "$(CopyFailed)"
  ${If} $RestoreFailed == "1"
    ; Preserve recovery files outside the automatically removed plugin folder.
    CreateDirectory "$INSTDIR\installer-recovery"
    CopyFiles /SILENT "$PLUGINSDIR\backup\*.*" "$INSTDIR\installer-recovery"
    DetailPrint "Recovery backup: $INSTDIR\installer-recovery"
    StrCpy $FailureMessage "$(RollbackFailed)"
  ${EndIf}
  Call Fail
  install_done:
SectionEnd

Section "Uninstall"
  Call un.AcquireLock
  !insertmacro ProbeFile "un." "SaruEditor.exe"
  !insertmacro ProbeFile "un." "SaruEditor.Updater.exe"
  !insertmacro ProbeFile "un." "LICENSE"
  !insertmacro ProbeFile "un." "third-party-licenses.txt"
  !insertmacro ProbeFile "un." "update.json"
  ClearErrors
  ; Never remove arbitrary documents, directories, or update/recovery backups.
  Delete "$INSTDIR\SaruEditor.exe"
  Delete "$INSTDIR\SaruEditor.Updater.exe"
  Delete "$INSTDIR\LICENSE"
  Delete "$INSTDIR\third-party-licenses.txt"
  Delete "$INSTDIR\update.json"
  ${If} ${Errors}
    StrCpy $FailureMessage "$(UninstallFailed)"
    Call un.Fail
  ${EndIf}
  ${If} $OwnRegistration == "1"
    Delete "$SMPROGRAMS\${PRODUCT_NAME}\${PRODUCT_NAME}.lnk"
    RMDir "$SMPROGRAMS\${PRODUCT_NAME}"
    DeleteRegKey HKCU "${UNINSTALL_KEY}"
    DeleteRegKey HKCU "${PRODUCT_KEY}"
  ${EndIf}
  Delete "$INSTDIR\Uninstall.exe"
  Call un.ReleaseLock
  Delete "$INSTDIR\.sarueditor-update.lock"
  SetOutPath "$TEMP"
  RMDir "$INSTDIR"
  SetErrorLevel 0
SectionEnd
