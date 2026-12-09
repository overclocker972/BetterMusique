; Installateur Windows de BetterMusique (Inno Setup 6).
; Installation pour l'utilisateur courant, sans droits administrateur. Les données (playlists, réglages)
; restent dans %APPDATA%\BetterMusique et ne sont jamais supprimées par la désinstallation.
; Compilation : iscc /DAppVersion=1.4.1 /DSourceDir=<dossier publié> /DOutputDir=<sortie> BetterMusique.iss

#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\artifacts\publish"
#endif
#ifndef OutputDir
  #define OutputDir "..\artifacts"
#endif

[Setup]
AppId={{6E0B7C1E-4B2F-4E33-9C5B-2B8E1F0BA7D1}
AppName=BetterMusique
AppVersion={#AppVersion}
AppVerName=BetterMusique {#AppVersion}
AppPublisher=BetterMusique
AppPublisherURL=https://github.com/overclocker972/BetterMusique
AppSupportURL=https://github.com/overclocker972/BetterMusique/issues
AppUpdatesURL=https://github.com/overclocker972/BetterMusique/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\BetterMusique
DefaultGroupName=BetterMusique
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=BetterMusique-{#AppVersion}-Setup
SetupIconFile=..\src\BetterMusique\Assets\BetterMusique.ico
UninstallDisplayIcon={app}\BetterMusique.exe
UninstallDisplayName=BetterMusique
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
LicenseFile=..\..\LICENSE

[Languages]
Name: "fr"; MessagesFile: "compiler:Languages\French.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
fr.LaunchAtLogin=Ouvrir BetterMusique à l'ouverture de session (dans la zone de notification)
en.LaunchAtLogin=Open BetterMusique when I sign in (in the notification area)
fr.Options=Options :
en.Options=Options:

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "startup"; Description: "{cm:LaunchAtLogin}"; GroupDescription: "{cm:Options}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
; Une mise à jour repart d'un dossier propre (anciens modules LibVLC, anciennes bibliothèques).
Type: filesandordirs; Name: "{app}\libvlc"

[Icons]
Name: "{autoprograms}\BetterMusique"; Filename: "{app}\BetterMusique.exe"
Name: "{autodesktop}\BetterMusique"; Filename: "{app}\BetterMusique.exe"; Tasks: desktopicon

[Registry]
; Même valeur que Réglages ▸ Général ▸ « Ouvrir BetterMusique à l'ouverture de session ».
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "BetterMusique"; ValueData: """{app}\BetterMusique.exe"" --background"; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\BetterMusique.exe"; Description: "{cm:LaunchProgram,BetterMusique}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM BetterMusique.exe"; Flags: runhidden; RunOnceId: "StopBetterMusique"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Value: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    { Démarrage automatique activé depuis les Réglages de l'app }
    if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'BetterMusique', Value) then
      RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'BetterMusique');
    { Économiseur d'écran : on ne laisse pas Windows pointer vers un fichier supprimé }
    if RegQueryStringValue(HKCU, 'Control Panel\Desktop', 'SCRNSAVE.EXE', Value) then
      if Pos('bettermusique.scr', Lowercase(Value)) > 0 then
        RegDeleteValue(HKCU, 'Control Panel\Desktop', 'SCRNSAVE.EXE');
  end;
end;
