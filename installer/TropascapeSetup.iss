; Tropascape Café ERP - Inno Setup installer script.
; Compile with build-release.ps1 (or ISCC.exe installer\TropascapeSetup.iss).
; Expects the published app in ..\publish\win-x64 (created by build-release.ps1).

#define MyAppName "Tropascape Café ERP"
#define MyAppVersion "1.0.0"
#define MyAppPublisher "Tropascape Café"
#define MyAppExeName "Tropascape.exe"

[Setup]
AppId={{6F1B7C2A-3D4E-4F5A-9B8C-1A2B3C4D5E6F}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\Tropascape Cafe ERP
DefaultGroupName=Tropascape Café ERP
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=TropascapeSetup
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; Admin rights are needed so the SQL Server LocalDB prerequisite can install silently on fresh PCs.
PrivilegesRequired=admin
CloseApplications=yes
CloseApplicationsFilter={#MyAppExeName}
UninstallDisplayIcon={app}\{#MyAppExeName}

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Additional shortcuts:"; Flags: unchecked

[Files]
; Everything from the published output: Tropascape.exe, Database\SchemaAndSeed.sql, appsettings.json and dependencies.
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
; Optional SQL Server LocalDB prerequisite. Bundled only when installer\prereqs\SqlLocalDB.msi exists at compile time.
#if FileExists("prereqs\SqlLocalDB.msi")
Source: "prereqs\SqlLocalDB.msi"; DestDir: "{tmp}"; Flags: deleteafterinstall
#endif

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\Uninstall {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
; Silent LocalDB install, only when no SQL Server instance is found and the MSI was bundled.
#if FileExists("prereqs\SqlLocalDB.msi")
Filename: "msiexec.exe"; Parameters: "/i ""{tmp}\SqlLocalDB.msi"" /qn IACCEPTSQLLOCALDBLICENSETERMS=YES"; StatusMsg: "Installing SQL Server LocalDB..."; Flags: waituntilterminated; Check: NeedsSqlServer
#endif
Filename: "{app}\{#MyAppExeName}"; Description: "Launch {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Code]
// True when neither SQL Server Express (SQLEXPRESS) nor SQL Server LocalDB is registered on this PC.
// Registry locations are based on the standard SQL Server setup layout; confirm on a test PC before release.
function NeedsSqlServer: Boolean;
begin
  Result := not (RegValueExists(HKLM, 'SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL', 'SQLEXPRESS')
                 or RegKeyExists(HKLM, 'SOFTWARE\Microsoft\Microsoft SQL Server Local DB\Installed Versions'));
end;
