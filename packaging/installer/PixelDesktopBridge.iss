; Installer for PixelDesktopBridge, made with Inno Setup (https://jrsoftware.org/isinfo.php).
; Called by packaging/build.ps1, which passes Version, Architecture and Source.

#ifndef Version
  #error Run packaging/build.ps1 instead of compiling this file by hand
#endif

[Setup]
AppId={{3BD1F0A6-A806-4CF3-8999-F08D565883FD}
AppName=PixelDesktopBridge
AppVersion={#Version}
AppVerName=PixelDesktopBridge {#Version}
AppPublisher=mkstvefx
AppPublisherURL=https://github.com/mkstvefx/PixelDesktopBridge
AppSupportURL=https://github.com/mkstvefx/PixelDesktopBridge/issues
VersionInfoVersion={#Version}
; Windows 10, version 1809
MinVersion=10.0.17763
#if Architecture == "arm64"
ArchitecturesAllowed=arm64
ArchitecturesInstallIn64BitMode=arm64
#else
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
#endif

; Installs for the person who runs it and needs no administrator. "/ALLUSERS" installs for everybody.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
DefaultDirName={autopf}\PixelDesktopBridge
DisableProgramGroupPage=yes
DisableReadyPage=yes

; Program.cs holds this mutex. Setup and uninstaller ask for the application to be closed as long as it exists, because closing it
; is what restores the phone.
AppMutex=PixelDesktopBridge
RestartApplications=no

WizardStyle=modern
SetupIconFile=..\..\src\PixelDesktopBridge.App\Assets\PixelDesktopBridge.ico
UninstallDisplayIcon={app}\PixelDesktopBridge.exe
UninstallDisplayName=PixelDesktopBridge
OutputDir=..\..\artifacts\release
OutputBaseFilename=PixelDesktopBridge-{#Version}-{#Architecture}-setup
Compression=lzma2/max
SolidCompression=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[InstallDelete]
; Files of an earlier version that the new one no longer has. Settings and logs are somewhere else.
Type: filesandordirs; Name: "{app}\scrcpy"
Type: filesandordirs; Name: "{app}\licenses"

[Files]
Source: "{#Source}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\PixelDesktopBridge"; Filename: "{app}\PixelDesktopBridge.exe"
Name: "{autodesktop}\PixelDesktopBridge"; Filename: "{app}\PixelDesktopBridge.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\PixelDesktopBridge.exe"; Description: "{cm:LaunchProgram,PixelDesktopBridge}"; Flags: nowait postinstall skipifsilent
; The application has started this setup to replace itself, see Program.cs.
Filename: "{app}\PixelDesktopBridge.exe"; Flags: nowait runasoriginaluser; Check: IsUpdate

[Code]
function IsUpdate(): Boolean;
begin
  Result := ExpandConstant('{param:update|0}') = '1';
end;

function IsInUse(const Name: String): Boolean;
var
  Stream: TFileStream;
begin
  Result := False;
  if FileExists(Name) then
    try
      Stream := TFileStream.Create(Name, fmOpenReadWrite or fmShareExclusive);
      Stream.Free;
    except
      Result := True;
    end;
end;

{ PixelDesktopBridge stops its adb when it closes. After a crash it may still run and would keep its files in use. The adb of
  another program is left alone. }
procedure StopAdb();
var
  Adb: String;
  Attempt, Code: Integer;
begin
  Adb := ExpandConstant('{app}\scrcpy\adb.exe');
  if not IsInUse(Adb) then
    exit;
  Exec(Adb, 'kill-server', '', SW_HIDE, ewWaitUntilTerminated, Code);
  for Attempt := 1 to 30 do
    if IsInUse(Adb) then
      Sleep(100);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopAdb();
  Result := '';
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Data: String;
begin
  if Step = usUninstall then
    StopAdb();
  Data := ExpandConstant('{localappdata}\PixelDesktopBridge');
  if (Step = usPostUninstall) and DirExists(Data) then
    if SuppressibleMsgBox('Remove your settings and logs as well?', mbConfirmation, MB_YESNO, IDNO) = IDYES then
      DelTree(Data, True, True, True);
end;
