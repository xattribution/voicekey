; Installs Voicekey for the person running it, without administrator rights, and lists it in Windows' installed apps.
Unicode true
ManifestDPIAware true
!include MUI2.nsh
!include FileFunc.nsh
!define KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\Voicekey"
!define RUN "Software\Microsoft\Windows\CurrentVersion\Run"

Name "Voicekey"
OutFile "dist\Voicekey-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\Voicekey"
RequestExecutionLevel user
SetCompressor lzma
VIProductVersion "${VERSION}.0"
VIAddVersionKey ProductName "Voicekey"
VIAddVersionKey FileDescription "Voicekey Setup"
VIAddVersionKey FileVersion "${VERSION}"
VIAddVersionKey ProductVersion "${VERSION}"
VIAddVersionKey LegalCopyright "Jared Kotvas"
!ifdef SH
	!uninstfinalize '"${SH}" -l tools/sign.sh "%1"' = 0
!endif

!define MUI_ICON "App\voicekey.ico"
!define MUI_UNICON "App\voicekey.ico"
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TITLE "Voicekey is installed"
!define MUI_FINISHPAGE_TEXT "It stays by the clock. Hold Right Ctrl and talk."
!define MUI_FINISHPAGE_RUN "$INSTDIR\Voicekey.exe"
!define MUI_FINISHPAGE_RUN_TEXT "Start Voicekey"
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_COMPONENTS
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE English

; Asks a running Voicekey to quit, and ends it if it has not after four seconds. Older versions do not know the question.
!macro CLOSE un
Function ${un}CloseVoicekey
	System::Call 'kernel32::OpenEventW(i 2, i 0, w "Voicekey.Quit") p .r0'
	${If} $0 P<> 0
		System::Call 'kernel32::SetEvent(p r0)'
		System::Call 'kernel32::CloseHandle(p r0)'
		StrCpy $1 0
		${Do}
			Sleep 200
			System::Call 'kernel32::OpenMutexW(i 0x100000, i 0, w "Voicekey.One") p .r0'
			${If} $0 P= 0
				Sleep 500
				Return
			${EndIf}
			System::Call 'kernel32::CloseHandle(p r0)'
			IntOp $1 $1 + 1
		${LoopUntil} $1 > 20
	${EndIf}
	nsExec::Exec 'taskkill /F /IM Voicekey.exe'
	Pop $0
	Sleep 500
FunctionEnd
!macroend
!insertmacro CLOSE ""
!insertmacro CLOSE "un."

Section
	Call CloseVoicekey
	SetOutPath "$INSTDIR"
	File "dist\Voicekey.exe"
	File "LICENSE"
	File "NOTICES.md"
	WriteUninstaller "$INSTDIR\Uninstall.exe"
	CreateShortcut "$SMPROGRAMS\Voicekey.lnk" "$INSTDIR\Voicekey.exe"
	WriteRegStr HKCU "${KEY}" DisplayName "Voicekey"
	WriteRegStr HKCU "${KEY}" DisplayVersion "${VERSION}"
	WriteRegStr HKCU "${KEY}" DisplayIcon "$INSTDIR\Voicekey.exe"
	WriteRegStr HKCU "${KEY}" Publisher "Jared Kotvas"
	WriteRegStr HKCU "${KEY}" URLInfoAbout "https://github.com/xattribution/voicekey"
	WriteRegStr HKCU "${KEY}" InstallLocation "$INSTDIR"
	WriteRegStr HKCU "${KEY}" UninstallString '"$INSTDIR\Uninstall.exe"'
	WriteRegStr HKCU "${KEY}" QuietUninstallString '"$INSTDIR\Uninstall.exe" /S'
	WriteRegDWORD HKCU "${KEY}" NoModify 1
	WriteRegDWORD HKCU "${KEY}" NoRepair 1
	${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
	WriteRegDWORD HKCU "${KEY}" EstimatedSize $0
	; Version 0.2 kept a copy of itself for starting with Windows. Point that at this one instead.
	Delete "$LOCALAPPDATA\Voicekey\Voicekey.exe"
	ReadRegStr $0 HKCU "${RUN}" "Voicekey"
	${If} $0 != ""
		WriteRegStr HKCU "${RUN}" "Voicekey" '"$INSTDIR\Voicekey.exe" --tray'
	${EndIf}
SectionEnd

Section "un.Voicekey"
	SectionIn RO
	Call un.CloseVoicekey
	Delete "$INSTDIR\Voicekey.exe"
	Delete "$INSTDIR\LICENSE"
	Delete "$INSTDIR\NOTICES.md"
	Delete "$INSTDIR\Uninstall.exe"
	RMDir "$INSTDIR"
	Delete "$SMPROGRAMS\Voicekey.lnk"
	RMDir /r "$TEMP\.net\Voicekey"
	DeleteRegValue HKCU "${RUN}" "Voicekey"
	DeleteRegKey HKCU "${KEY}"
SectionEnd

Section "un.Settings, My words and speech model"
	RMDir /r "$LOCALAPPDATA\Voicekey"
SectionEnd
