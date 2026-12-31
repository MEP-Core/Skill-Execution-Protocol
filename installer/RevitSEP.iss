#define AppName "Revit SEP"
#define AppVersion "2.0.0"
#define AppPublisher "SEP"
#define DistRoot "..\dist"

[Setup]
AppId={{9E6B2C14-7F31-4D8A-B8E2-202600000001}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
; Install binaries into pure-ASCII machine-wide C:\ProgramData\RevitSEP (never breaks on Cyrillic usernames!)
DefaultDirName={commonappdata}\RevitSEP
DisableDirPage=yes
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir={#DistRoot}\installer
OutputBaseFilename=RevitSEP_Setup_v{#AppVersion}
SetupIconFile=..\RevitSep.Tray\Assets\sep_logo.ico
WizardImageFile=wizard_banner.bmp
WizardSmallImageFile=wizard_small.bmp
WizardImageStretch=yes
UninstallDisplayIcon={commonappdata}\RevitSEP\app\RevitSep.Tray.exe,0
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
UsedUserAreasWarning=no
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ChangesEnvironment=yes
CloseApplications=yes
CloseApplicationsFilter=RevitSep.Tray.exe,sep.exe

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Types]
Name: "full"; Description: "Автоматическая установка (все найденные версии Revit)"
Name: "custom"; Description: "Выборочная установка"; Flags: iscustom

[Components]
Name: "core"; Description: "Платформа SEP (трей, CLI sep.exe и базовые скиллы)"; Types: full custom; Flags: fixed
Name: "revit2021"; Description: "Плагин для Autodesk Revit 2021"; Types: full; Check: IsRevitInstalled('2021')
Name: "revit2022"; Description: "Плагин для Autodesk Revit 2022"; Types: full; Check: IsRevitInstalled('2022')
Name: "revit2023"; Description: "Плагин для Autodesk Revit 2023"; Types: full; Check: IsRevitInstalled('2023')
Name: "revit2024"; Description: "Плагин для Autodesk Revit 2024"; Types: full; Check: IsRevitInstalled('2024')
Name: "revit2025"; Description: "Плагин для Autodesk Revit 2025"; Types: full; Check: IsRevitInstalled('2025')

[Tasks]
Name: "autostart"; Description: "Запускать платформу SEP в трее вместе с Windows"; GroupDescription: "Дополнительно:"
Name: "addpath"; Description: "Добавить команду sep в системный PATH (для любых ИИ-агентов и терминалов)"; GroupDescription: "Дополнительно:"
Name: "trustcert"; Description: "Установить сертификат доверия SEP (убирает окно «Надстройка без подписи» в Revit)"; GroupDescription: "Дополнительно:"
Name: "setupagents"; Description: "Сразу подключить скиллы SEP ко всем найденным ИИ-агентам"; GroupDescription: "Дополнительно:"

[Files]
; Shared self-contained .NET 8 runtime + sep.exe + RevitSep.Tray.exe (ASCII path C:\ProgramData\RevitSEP\app)
Source: "{#DistRoot}\app\*"; DestDir: "{commonappdata}\RevitSEP\app"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: core

; Bundled skills catalog (seeded automatically into each user's %LocalAppData%\RevitSEP\skills)
Source: "{#DistRoot}\skills\*"; DestDir: "{commonappdata}\RevitSEP\skills"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: core

; Public Authenticode certificate (no private key, ASCII path so certutil never fails on Cyrillic profiles)
Source: "{#DistRoot}\certs\RevitSepLocalPublisher.cer"; DestDir: "{commonappdata}\RevitSEP\certs"; Flags: ignoreversion skipifsourcedoesntexist; Components: core

; Revit Addin binaries per installed Revit version (ASCII path C:\ProgramData\RevitSEP\addin\R20XX)
Source: "{#DistRoot}\Addin_R2021\*"; DestDir: "{commonappdata}\RevitSEP\addin\R2021"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2021
Source: "{#DistRoot}\Addin_R2022\*"; DestDir: "{commonappdata}\RevitSEP\addin\R2022"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2022
Source: "{#DistRoot}\Addin_R2023\*"; DestDir: "{commonappdata}\RevitSEP\addin\R2023"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2023
Source: "{#DistRoot}\Addin_R2024\*"; DestDir: "{commonappdata}\RevitSEP\addin\R2024"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2024
Source: "{#DistRoot}\Addin_R2025\*"; DestDir: "{commonappdata}\RevitSEP\addin\R2025"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2025

[Icons]
Name: "{commonprograms}\{#AppName}\SEP — Менеджер скиллов и MCP"; Filename: "{commonappdata}\RevitSEP\app\RevitSep.Tray.exe"; IconFilename: "{commonappdata}\RevitSEP\app\RevitSep.Tray.exe"
Name: "{commonprograms}\{#AppName}\Удалить {#AppName}"; Filename: "{uninstallexe}"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "RevitSepTray"; ValueData: """{commonappdata}\RevitSEP\app\RevitSep.Tray.exe"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
; Trust public SEP certificate silently (one UAC prompt already approved by installer)
Filename: "certutil.exe"; Parameters: "-addstore -f Root ""{commonappdata}\RevitSEP\certs\RevitSepLocalPublisher.cer"""; Flags: runhidden waituntilterminated; Tasks: trustcert; Check: FileExists(ExpandConstant('{commonappdata}\RevitSEP\certs\RevitSepLocalPublisher.cer'))
Filename: "certutil.exe"; Parameters: "-addstore -f TrustedPublisher ""{commonappdata}\RevitSEP\certs\RevitSepLocalPublisher.cer"""; Flags: runhidden waituntilterminated; Tasks: trustcert; Check: FileExists(ExpandConstant('{commonappdata}\RevitSEP\certs\RevitSepLocalPublisher.cer'))

; Deploy active skills to all detected local AI agents under the invoking user's profile
Filename: "{commonappdata}\RevitSEP\app\sep.exe"; Parameters: "setup-agent"; Flags: runhidden waituntilterminated runasoriginaluser; Tasks: setupagents

; Launch SEP Tray UI under the invoking user's profile right after finish
Filename: "{commonappdata}\RevitSEP\app\RevitSep.Tray.exe"; Description: "Запустить SEP в трее и выбрать скиллы"; Flags: nowait postinstall skipifsilent runasoriginaluser

[UninstallRun]
Filename: "taskkill.exe"; Parameters: "/F /IM RevitSep.Tray.exe"; Flags: runhidden waituntilterminated; RunOnceId: "KillSepTray"

[UninstallDelete]
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2021\RevitSep.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2022\RevitSep.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2023\RevitSep.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2024\RevitSep.addin"
Type: files; Name: "{commonappdata}\Autodesk\Revit\Addins\2025\RevitSep.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2021\RevitSep.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2022\RevitSep.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2023\RevitSep.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2024\RevitSep.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2025\RevitSep.addin"
Type: filesandordirs; Name: "{commonappdata}\RevitSEP\app"
Type: filesandordirs; Name: "{commonappdata}\RevitSEP\addin"
Type: filesandordirs; Name: "{commonappdata}\RevitSEP\certs"
Type: filesandordirs; Name: "{commonappdata}\RevitSEP\skills"

[Code]
function IsRevitInstalled(Year: string): Boolean;
begin
  Result :=
    FileExists('C:\Program Files\Autodesk\Revit ' + Year + '\Revit.exe') or
    FileExists('D:\Program Files\Autodesk\Revit ' + Year + '\Revit.exe') or
    FileExists('E:\Program Files\Autodesk\Revit ' + Year + '\Revit.exe');
end;

function XmlEscape(S: string): string;
begin
  Result := S;
  StringChangeEx(Result, '&', '&amp;', True);
  StringChangeEx(Result, '<', '&lt;', True);
  StringChangeEx(Result, '>', '&gt;', True);
end;

procedure WriteRevitManifest(Year: string);
var
  AddinDir, ManifestPath, LegacyManifest, DllPath: string;
  Lines: TArrayOfString;
begin
  // Remove legacy per-user manifest to avoid duplicate AddInId conflicts on upgrade
  LegacyManifest := ExpandConstant('{userappdata}\Autodesk\Revit\Addins\' + Year + '\RevitSep.addin');
  if FileExists(LegacyManifest) then
    DeleteFile(LegacyManifest);

  // Write machine-wide manifest in pure-ASCII C:\ProgramData\Autodesk\Revit\Addins\<Year>\
  AddinDir := ExpandConstant('{commonappdata}\Autodesk\Revit\Addins\' + Year);
  ForceDirectories(AddinDir);
  DllPath := ExpandConstant('{commonappdata}\RevitSEP\addin\R' + Year + '\RevitSep.Addin.dll');
  ManifestPath := AddinDir + '\RevitSep.addin';

  SetArrayLength(Lines, 11);
  Lines[0]  := '<?xml version="1.0" encoding="utf-8"?>';
  Lines[1]  := '<RevitAddIns>';
  Lines[2]  := '  <AddIn Type="Application">';
  Lines[3]  := '    <Name>Revit SEP (Skill-Execution Protocol)</Name>';
  Lines[4]  := '    <Assembly>' + XmlEscape(DllPath) + '</Assembly>';
  Lines[5]  := '    <AddInId>9E6B2C14-7F31-4D8A-B8E2-20260000' + Year + '</AddInId>';
  Lines[6]  := '    <FullClassName>RevitSep.Addin.SepApplication</FullClassName>';
  Lines[7]  := '    <VendorId>MEPC</VendorId>';
  Lines[8]  := '    <VendorDescription>Revit SEP (Skill-Execution Protocol) Runner</VendorDescription>';
  Lines[9]  := '  </AddIn>';
  Lines[10] := '</RevitAddIns>';

  // Always write genuine UTF-8 without BOM (never ANSI/CP1251!)
  SaveStringsToUTF8FileWithoutBOM(ManifestPath, Lines, False);
end;

procedure AddDirToSystemPath(Dir: string);
var
  OrigPath, NewPath: string;
begin
  if not RegQueryStringValue(HKEY_LOCAL_MACHINE, 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', 'Path', OrigPath) then
    OrigPath := '';

  if Pos(Uppercase(Dir), Uppercase(OrigPath)) > 0 then
    Exit;

  if (OrigPath <> '') and (OrigPath[Length(OrigPath)] <> ';') then
    NewPath := OrigPath + ';' + Dir
  else
    NewPath := OrigPath + Dir;

  RegWriteExpandStringValue(HKEY_LOCAL_MACHINE, 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', 'Path', NewPath);
end;

procedure RemoveDirFromPathKey(RootKey: Integer; SubKey, Dir: string);
var
  OrigPath, UpperPath, UpperDir: string;
  P: Integer;
begin
  if not RegQueryStringValue(RootKey, SubKey, 'Path', OrigPath) then
    Exit;

  UpperPath := Uppercase(OrigPath);
  UpperDir := Uppercase(Dir);
  P := Pos(UpperDir, UpperPath);
  if P = 0 then Exit;

  Delete(OrigPath, P, Length(Dir));
  StringChangeEx(OrigPath, ';;', ';', True);
  if (Length(OrigPath) > 0) and (OrigPath[Length(OrigPath)] = ';') then
    Delete(OrigPath, Length(OrigPath), 1);

  RegWriteExpandStringValue(RootKey, SubKey, 'Path', OrigPath);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec('taskkill.exe', '/F /IM RevitSep.Tray.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Result := '';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    if WizardIsComponentSelected('revit2021') then WriteRevitManifest('2021');
    if WizardIsComponentSelected('revit2022') then WriteRevitManifest('2022');
    if WizardIsComponentSelected('revit2023') then WriteRevitManifest('2023');
    if WizardIsComponentSelected('revit2024') then WriteRevitManifest('2024');
    if WizardIsComponentSelected('revit2025') then WriteRevitManifest('2025');

    if WizardIsTaskSelected('addpath') then
    begin
      AddDirToSystemPath(ExpandConstant('{commonappdata}\RevitSEP\app'));
      // Clean legacy per-user path if upgrading from old build
      RemoveDirFromPathKey(HKEY_CURRENT_USER, 'Environment', ExpandConstant('{localappdata}\RevitSEP\app'));
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RemoveDirFromPathKey(HKEY_LOCAL_MACHINE, 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment', ExpandConstant('{commonappdata}\RevitSEP\app'));
    RemoveDirFromPathKey(HKEY_CURRENT_USER, 'Environment', ExpandConstant('{localappdata}\RevitSEP\app'));
  end;
end;
