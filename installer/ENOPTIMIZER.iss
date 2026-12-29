; ENOPTIMIZER installer. Built by build/release.ps1:
;   ISCC /DAppVersion=1.0.0 /DSource=<publish folder> /DOut=<output folder> installer\ENOPTIMIZER.iss
; /DTest builds a private copy that needs no administrator, writes no registry key and makes no shortcut.
#ifndef AppVersion
  #error AppVersion is missing
#endif
#ifndef Source
  #error Source is missing
#endif
#ifndef Out
  #define Out "..\release"
#endif

[Setup]
#ifdef Test
AppId=ENOPTIMIZER-Test
PrivilegesRequired=lowest
CreateUninstallRegKey=no
OutputBaseFilename=ENOPTIMIZER-Test-{#AppVersion}
#else
AppId={{6B1D3B9E-6A0C-4E0B-9B53-0F1F0C6E2A71}
PrivilegesRequired=admin
OutputBaseFilename=ENOPTIMIZER-Setup-{#AppVersion}
#endif
AppName=ENOPTIMIZER
AppVersion={#AppVersion}
AppVerName=ENOPTIMIZER {#AppVersion}
AppPublisher=Enes Çimen
AppCopyright=© 2026 ENOPTIMIZER. Developed by Enes Çimen.
AppPublisherURL=https://enoptimizer.netlify.app
AppSupportURL=https://github.com/enescmn/ENOPTIMIZER/issues
AppUpdatesURL=https://github.com/enescmn/ENOPTIMIZER/releases
VersionInfoVersion={#AppVersion}
VersionInfoDescription=ENOPTIMIZER Setup
DefaultDirName={autopf}\ENOPTIMIZER
DisableProgramGroupPage=yes
DisableWelcomePage=no
UsePreviousTasks=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#Out}
SetupIconFile=..\src\Enoptimizer.App\Assets\enoptimizer.ico
UninstallDisplayIcon={app}\ENOPTIMIZER.exe
UninstallDisplayName=ENOPTIMIZER
WizardStyle=modern dynamic
WizardImageFile=wizard.png
WizardSmallImageFile=wizard-small.png
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
ShowLanguageDialog=auto

[Languages]
Name: "tr"; MessagesFile: "compiler:Languages\Turkish.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
tr.KeepData=ENOPTIMIZER ayarların ve ölçüm geçmişin bu bilgisayarda kalsın mı?%n%nEvet: Kalır, yeniden kurduğunda devam edersin.%nHayır: Kalıcı olarak silinir. Windows ayarlarını geri alma kayıtları da silinir.
en.KeepData=Keep your ENOPTIMIZER settings and measurement history on this PC?%n%nYes: they stay, and you continue where you left off after a reinstall.%nNo: they are deleted permanently, including the records used to undo Windows settings.
tr.TestFailed=Yeni sürüm bu bilgisayarda başlatılamadı. Önceki sürüm geri yüklendi.
en.TestFailed=The new version could not start on this PC. The previous version was restored.
tr.FirstFailed=ENOPTIMIZER kuruldu ama açılış denetimini geçemedi. Lütfen destek sayfasına yaz.
en.FirstFailed=ENOPTIMIZER was installed but did not pass its start-up check. Please contact support.

[Tasks]
#ifndef Test
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
#endif

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "..\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
#ifndef Test
Name: "{autoprograms}\ENOPTIMIZER"; Filename: "{app}\ENOPTIMIZER.exe"
Name: "{autodesktop}\ENOPTIMIZER"; Filename: "{app}\ENOPTIMIZER.exe"; Tasks: desktopicon
#endif

[Run]
#ifndef Test
Filename: "{app}\ENOPTIMIZER.exe"; Description: "{cm:LaunchProgram,ENOPTIMIZER}"; Flags: nowait postinstall skipifsilent runasoriginaluser
Filename: "{app}\ENOPTIMIZER.exe"; Parameters: "{code:RelaunchArgs}"; Flags: nowait runasoriginaluser; Check: IsUpdate
#endif

[UninstallDelete]
Type: filesandordirs; Name: "{app}\previous"

[Code]
var Restored: Boolean;

function IsUpdate: Boolean;
begin
  Result := ExpandConstant('{param:UPDATE|0}') = '1';
end;

function RelaunchArgs(Param: String): String;
begin
  if Restored then Result := '--update-failed' else Result := '';
end;

{ Copies the program files of one folder level. }
function CopyAll(FromDir, ToDir: String): Boolean;
var F: TFindRec;
begin
  Result := True;
  if FindFirst(FromDir + '\*', F) then
  try
    repeat
      if (F.Attributes and FILE_ATTRIBUTE_DIRECTORY = 0) and (Pos('unins', LowerCase(F.Name)) <> 1) then
        if not CopyFile(FromDir + '\' + F.Name, ToDir + '\' + F.Name, False) then Result := False;
    until not FindNext(F);
  finally
    FindClose(F);
  end;
end;

{ An update keeps the working version until the new one has proved that it starts. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var App, Prev: String;
begin
  Result := '';
  App := ExpandConstant('{app}');
  Prev := App + '\previous';
  if FileExists(App + '\ENOPTIMIZER.exe') then
  begin
    DelTree(Prev, True, True, True);
    if not (ForceDirectories(Prev) and CopyAll(App, Prev)) then
      Result := 'Backup of the installed version failed: ' + Prev;
  end;
end;

function SelfTest: Boolean;
var Code: Integer;
begin
  Result := Exec(ExpandConstant('{app}\ENOPTIMIZER.exe'), '--selftest', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  Log('Self test result: ' + IntToStr(Code));
end;

procedure CurStepChanged(Step: TSetupStep);
var App: String;
begin
  if Step <> ssPostInstall then Exit;
  App := ExpandConstant('{app}');
  if SelfTest then Exit;
  if FileExists(App + '\previous\ENOPTIMIZER.exe') then
  begin
    Restored := CopyAll(App + '\previous', App);
    Log('Previous version restored');
    SuppressibleMsgBox(CustomMessage('TestFailed'), mbError, MB_OK, IDOK);
  end
  else
    SuppressibleMsgBox(CustomMessage('FirstFailed'), mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var Data: String;
begin
#ifndef Test
  if Step = usUninstall then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'ENOPTIMIZER');
  if Step = usPostUninstall then
  begin
    Data := ExpandConstant('{userappdata}\ENOPTIMIZER');
    if DirExists(Data) and (SuppressibleMsgBox(CustomMessage('KeepData'), mbConfirmation, MB_YESNO, IDYES) = IDNO) then
      DelTree(Data, True, True, True);
  end;
#endif
end;
