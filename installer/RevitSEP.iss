#define AppName "Revit SEP"
#define AppVersion "1.0.0"
#define AppPublisher "SEP"
#define DistRoot "..\dist"

[Setup]
AppId={{9E6B2C14-7F31-4D8A-B8E2-202600000001}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
DefaultDirName={localappdata}\RevitSEP
DisableDirPage=yes
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
OutputDir={#DistRoot}\installer
OutputBaseFilename=RevitSEP_Setup_v{#AppVersion}
SetupIconFile=..\RevitSep.Tray\Assets\sep_logo.ico
UninstallDisplayIcon={localappdata}\RevitSEP\app\RevitSep.Tray.exe
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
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
Name: "revit2023"; Description: "Плагин для Autodesk Revit 2023"; Types: full; Check: IsRevitInstalled('2023')
Name: "revit2024"; Description: "Плагин для Autodesk Revit 2024"; Types: full; Check: IsRevitInstalled('2024')
Name: "revit2025"; Description: "Плагин для Autodesk Revit 2025"; Types: full; Check: IsRevitInstalled('2025')

[Tasks]
Name: "autostart"; Description: "Запускать платформу SEP в трее вместе с Windows"; GroupDescription: "Дополнительно:"
Name: "addpath"; Description: "Добавить команду sep в PATH (для любых ИИ-агентов и терминалов)"; GroupDescription: "Дополнительно:"
Name: "trustcert"; Description: "Установить сертификат доверия SEP (убирает окно «Надстройка без подписи» в Revit)"; GroupDescription: "Дополнительно:"
Name: "setupagents"; Description: "Сразу подключить скиллы SEP ко всем найденным ИИ-агентам"; GroupDescription: "Дополнительно:"

[Files]
; Shared self-contained .NET 8 runtime + sep.exe + RevitSep.Tray.exe
Source: "{#DistRoot}\app\*"; DestDir: "{localappdata}\RevitSEP\app"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: core

; Canonical skills catalog (read by sep connect / sep skills / RevitSep.Tray)
Source: "{#DistRoot}\skills\*"; DestDir: "{localappdata}\RevitSEP\skills"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: core

; Public Authenticode certificate (no private key)
Source: "{#DistRoot}\certs\RevitSepLocalPublisher.cer"; DestDir: "{localappdata}\RevitSEP\certs"; Flags: ignoreversion skipifsourcedoesntexist; Components: core

; Revit Addin binaries per installed Revit version
Source: "{#DistRoot}\Addin_R2021\*"; DestDir: "{localappdata}\RevitSEP\addin\R2021"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2021
Source: "{#DistRoot}\Addin_R2023\*"; DestDir: "{localappdata}\RevitSEP\addin\R2023"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2023
Source: "{#DistRoot}\Addin_R2024\*"; DestDir: "{localappdata}\RevitSEP\addin\R2024"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2024
Source: "{#DistRoot}\Addin_R2025\*"; DestDir: "{localappdata}\RevitSEP\addin\R2025"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2025

[Icons]
Name: "{userprograms}\{#AppName}\SEP — Платформа скиллов"; Filename: "{localappdata}\RevitSEP\app\RevitSep.Tray.exe"
Name: "{userprograms}\{#AppName}\Удалить {#AppName}"; Filename: "{uninstallexe}"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "RevitSepTray"; ValueData: """{localappdata}\RevitSEP\app\RevitSep.Tray.exe"" --minimized"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
; Trust public SEP certificate silently (one UAC prompt already approved by installer)
Filename: "certutil.exe"; Parameters: "-addstore -f Root ""{localappdata}\RevitSEP\certs\RevitSepLocalPublisher.cer"""; Flags: runhidden waituntilterminated; Tasks: trustcert; Check: FileExists(ExpandConstant('{localappdata}\RevitSEP\certs\RevitSepLocalPublisher.cer'))
Filename: "certutil.exe"; Parameters: "-addstore -f TrustedPublisher ""{localappdata}\RevitSEP\certs\RevitSepLocalPublisher.cer"""; Flags: runhidden waituntilterminated; Tasks: trustcert; Check: FileExists(ExpandConstant('{localappdata}\RevitSEP\certs\RevitSepLocalPublisher.cer'))

; Deploy active skills to all detected local AI agents
Filename: "{localappdata}\RevitSEP\app\sep.exe"; Parameters: "setup-agent"; Flags: runhidden waituntilterminated; Tasks: setupagents

; Launch SEP Tray UI right after finish so user can immediately review/pick skills
Filename: "{localappdata}\RevitSEP\app\RevitSep.Tray.exe"; Description: "Запустить SEP в трее и выбрать скиллы"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "taskkill.exe"; Parameters: "/F /IM RevitSep.Tray.exe"; Flags: runhidden waituntilterminated; RunOnceId: "KillSepTray"

[UninstallDelete]
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2021\RevitSep.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2023\RevitSep.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2024\RevitSep.addin"
Type: files; Name: "{userappdata}\Autodesk\Revit\Addins\2025\RevitSep.addin"
Type: filesandordirs; Name: "{localappdata}\RevitSEP\app"
Type: filesandordirs; Name: "{localappdata}\RevitSEP\addin"
Type: filesandordirs; Name: "{localappdata}\RevitSEP\instances"

[Code]
function IsRevitInstalled(Year: string): Boolean;
begin
  Result :=
    FileExists('C:\Program Files\Autodesk\Revit ' + Year + '\Revit.exe') or
    FileExists('D:\Program Files\Autodesk\Revit ' + Year + '\Revit.exe') or
    FileExists('E:\Program Files\Autodesk\Revit ' + Year + '\Revit.exe');
end;

procedure WriteRevitManifest(Year: string);
var
  AddinDir, ManifestPath, DllPath, Content: string;
begin
  AddinDir := ExpandConstant('{userappdata}\Autodesk\Revit\Addins\' + Year);
  ForceDirectories(AddinDir);
  DllPath := ExpandConstant('{localappdata}\RevitSEP\addin\R' + Year + '\RevitSep.Addin.dll');
  ManifestPath := AddinDir + '\RevitSep.addin';

  Content :=
    '<?xml version="1.0" encoding="utf-8"?>' + #13#10 +
    '<RevitAddIns>' + #13#10 +
    '  <AddIn Type="Application">' + #13#10 +
    '    <Name>Revit SEP (Skill-Execution Protocol)</Name>' + #13#10 +
    '    <Assembly>' + DllPath + '</Assembly>' + #13#10 +
    '    <AddInId>9E6B2C14-7F31-4D8A-B8E2-20260000' + Year + '</AddInId>' + #13#10 +
    '    <FullClassName>RevitSep.Addin.SepApplication</FullClassName>' + #13#10 +
    '    <VendorId>MEPC</VendorId>' + #13#10 +
    '    <VendorDescription>Revit SEP (Skill-Execution Protocol) Runner</VendorDescription>' + #13#10 +
    '  </AddIn>' + #13#10 +
    '</RevitAddIns>';

  SaveStringToFile(ManifestPath, Content, False);
end;

procedure AddDirToUserPath(Dir: string);
var
  OrigPath, NewPath: string;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', OrigPath) then
    OrigPath := '';

  if Pos(Uppercase(Dir), Uppercase(OrigPath)) > 0 then
    Exit;

  if (OrigPath <> '') and (OrigPath[Length(OrigPath)] <> ';') then
    NewPath := OrigPath + ';' + Dir
  else
    NewPath := OrigPath + Dir;

  RegWriteExpandStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', NewPath);
end;

procedure RemoveDirFromUserPath(Dir: string);
var
  OrigPath, UpperPath, UpperDir: string;
  P: Integer;
begin
  if not RegQueryStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', OrigPath) then
    Exit;

  UpperPath := Uppercase(OrigPath);
  UpperDir := Uppercase(Dir);
  P := Pos(UpperDir, UpperPath);
  if P = 0 then Exit;

  Delete(OrigPath, P, Length(Dir));
  StringChangeEx(OrigPath, ';;', ';', True);
  if (Length(OrigPath) > 0) and (OrigPath[Length(OrigPath)] = ';') then
    Delete(OrigPath, Length(OrigPath), 1);

  RegWriteExpandStringValue(HKEY_CURRENT_USER, 'Environment', 'Path', OrigPath);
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
    if WizardIsComponentSelected('revit2023') then WriteRevitManifest('2023');
    if WizardIsComponentSelected('revit2024') then WriteRevitManifest('2024');
    if WizardIsComponentSelected('revit2025') then WriteRevitManifest('2025');

    if WizardIsTaskSelected('addpath') then
      AddDirToUserPath(ExpandConstant('{localappdata}\RevitSEP\app'));
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RemoveDirFromUserPath(ExpandConstant('{localappdata}\RevitSEP\app'));
  end;
end;
