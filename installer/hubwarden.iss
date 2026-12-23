; HubWarden installer (Inno Setup 6). Built by CI:
;   ISCC.exe /DAppVersion=0.2.0 /DArch=x64 installer\hubwarden.iss
#ifndef AppVersion
  #define AppVersion "0.2.0"
#endif
#ifndef Arch
  #define Arch "x64"
#endif
#define SourceDir "..\artifacts\publish\" + Arch
#define AppGuid "6F1D2B7A-3C4E-4B8F-9A1D-B17C5E0A9F42"

[Setup]
; Never change AppId: Windows uses it to find and upgrade the installed copy.
AppId={{{#AppGuid}}
AppName=HubWarden
AppVersion={#AppVersion}
AppPublisher=HubWarden contributors
AppPublisherURL=https://github.com/Abriel-FR/HubWarden
AppSupportURL=https://github.com/Abriel-FR/HubWarden/issues
DefaultDirName={autopf}\HubWarden
; Always show the folder page (also on upgrade), Program Files proposed by default.
DisableDirPage=no
DisableProgramGroupPage=yes
; Installed per machine so that only administrators can modify the files, in
; particular HubWarden.Elevated.exe (run through UAC). A folder outside Program
; Files is checked and locked down by the [Code] section below.
PrivilegesRequired=admin
MinVersion=10.0.22000
ArchitecturesAllowed={#Arch}compatible
ArchitecturesInstallIn64BitMode={#Arch}compatible
LicenseFile=..\LICENSE
SetupIconFile=..\src\HubWarden.App\Assets\HubWarden.ico
UninstallDisplayIcon={app}\HubWarden.exe
UninstallDisplayName=HubWarden
OutputDir=Output
OutputBaseFilename=HubWarden-Setup-{#AppVersion}-{#Arch}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; One file per display scale (100, 150, 200 %). The large image is on the last page, the small one on the others.
WizardImageFile=images\wizard-164.bmp,images\wizard-246.bmp,images\wizard-328.bmp
WizardSmallImageFile=images\wizard-small-55.bmp,images\wizard-small-83.bmp,images\wizard-small-110.bmp
CloseApplications=yes
; No file association here: this makes Explorer refresh its icons, or it can keep showing a cached old one after an upgrade.
ChangesAssociations=yes

[Languages]
; The privacy summary is shown before installing (SignPath Foundation terms; our own transparency rule).
Name: "english"; MessagesFile: "compiler:Default.isl"; InfoBeforeFile: "privacy-en.txt"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"; InfoBeforeFile: "privacy-fr.txt"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
; Upgrade from 1.x: remove debug symbols and the ~100 language folders that are no longer shipped.
; Everything still in the package is copied again just after, and user data lives in %LOCALAPPDATA%.
Type: files; Name: "{app}\*.pdb"
Type: filesandordirs; Name: "{app}\??-??"
Type: filesandordirs; Name: "{app}\??-???"
Type: filesandordirs; Name: "{app}\???-??"
Type: filesandordirs; Name: "{app}\??-????-??"
Type: filesandordirs; Name: "{app}\??-????-???"
Type: filesandordirs; Name: "{app}\???-????-??"
Type: filesandordirs; Name: "{app}\??-????"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\HubWarden"; Filename: "{app}\HubWarden.exe"; IconFilename: "{app}\Assets\HubWarden.ico"
Name: "{autodesktop}\HubWarden"; Filename: "{app}\HubWarden.exe"; IconFilename: "{app}\Assets\HubWarden.ico"; Tasks: desktopicon

[Run]
; runasoriginaluser: the app must start without admin rights after setup.
Filename: "{app}\HubWarden.exe"; Description: "{cm:LaunchProgram,HubWarden}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[CustomMessages]
english.DirNotLocal=Choose a folder on a local fixed drive (not a network share, USB stick or memory card).
french.DirNotLocal=Choisissez un dossier sur un disque local fixe (pas un partage réseau, une clé USB ni une carte mémoire).
english.DirRoot=Choose a folder, not the root of a drive (for example D:\Apps\HubWarden).
french.DirRoot=Choisissez un dossier, pas la racine d'un disque (par exemple D:\Apps\HubWarden).
english.DirUnsafe=This folder is not allowed: user profiles, Windows and ProgramData can be changed by programs running without administrator rights.
french.DirUnsafe=Ce dossier n'est pas autorisé : les profils utilisateur, Windows et ProgramData peuvent être modifiés par des programmes sans droits administrateur.
english.DirNotEmpty=This folder already contains files. Choose an empty or new folder.
french.DirNotEmpty=Ce dossier contient déjà des fichiers. Choisissez un dossier vide ou nouveau.
english.DirOutsidePF=You chose a folder outside Program Files.%n%nHubWarden contains a helper that runs with administrator rights. Setup will lock this folder so that only administrators can change its files.%n%nAvoid a parent folder that standard users can rename (for example a folder you created yourself on another drive). Program Files is the safest choice.%n%nContinue with this folder?
french.DirOutsidePF=Vous avez choisi un dossier hors de Program Files.%n%nHubWarden contient un module qui s'exécute avec les droits administrateur. L'installation va verrouiller ce dossier pour que seuls les administrateurs puissent modifier ses fichiers.%n%nÉvitez un dossier parent qu'un utilisateur standard peut renommer (par exemple un dossier que vous avez créé vous-même sur un autre disque). Program Files reste le choix le plus sûr.%n%nContinuer avec ce dossier ?
english.LockFailed=Setup could not restrict the permissions of the installation folder (the drive may not support them). Choose another folder, for example in Program Files.
french.LockFailed=L'installation n'a pas pu restreindre les droits du dossier d'installation (le disque ne les gère peut-être pas). Choisissez un autre dossier, par exemple dans Program Files.
english.OldUninstallFailed=Setup could not remove the previous HubWarden installation. Uninstall it from Windows Settings, then run Setup again.
french.OldUninstallFailed=L'installation n'a pas pu supprimer la version précédente de HubWarden. Désinstallez-la depuis les Paramètres Windows, puis relancez l'installation.

[Code]
const
  DRIVE_FIXED = 3;
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#AppGuid}}_is1';

function GetDriveType(lpRootPathName: String): Cardinal;
  external 'GetDriveTypeW@kernel32.dll stdcall';

// True when Path is Folder itself or inside it (case-insensitive).
function IsUnder(Path, Folder: String): Boolean;
begin
  Path := Lowercase(AddBackslash(Path));
  Folder := Lowercase(AddBackslash(Folder));
  Result := (Folder <> '\') and (Copy(Path, 1, Length(Folder)) = Folder);
end;

function IsInProgramFiles(Path: String): Boolean;
begin
  Result := IsUnder(Path, ExpandConstant('{commonpf64}')) or IsUnder(Path, ExpandConstant('{commonpf32}'));
end;

function IsEmptyDir(Dir: String): Boolean;
var
  F: TFindRec;
begin
  Result := True;
  if FindFirst(AddBackslash(Dir) + '*', F) then
  try
    repeat
      if (F.Name <> '.') and (F.Name <> '..') then
      begin
        Result := False;
        Exit;
      end;
    until not FindNext(F);
  finally
    FindClose(F);
  end;
end;

// An existing HubWarden install may be reused (upgrade or repair).
function IsHubWardenDir(Dir: String): Boolean;
begin
  Result := ((WizardForm.PrevAppDir <> '') and (CompareText(RemoveBackslash(Dir), RemoveBackslash(WizardForm.PrevAppDir)) = 0))
    or (FileExists(AddBackslash(Dir) + 'HubWarden.exe') and FileExists(AddBackslash(Dir) + 'unins000.dat'));
end;

// Returns an error message, or '' when the folder is acceptable.
function CheckInstallDir(Dir: String): String;
begin
  Result := '';
  Dir := RemoveBackslash(Dir);
  if (Length(Dir) < 3) or (Copy(Dir, 2, 2) <> ':\') or (GetDriveType(Copy(Dir, 1, 3)) <> DRIVE_FIXED) then
    Result := CustomMessage('DirNotLocal')
  else if Length(Dir) <= 3 then
    Result := CustomMessage('DirRoot')
  else if IsUnder(Dir, ExtractFileDir(GetEnv('USERPROFILE'))) or IsUnder(Dir, ExpandConstant('{win}'))
    or IsUnder(Dir, ExpandConstant('{commonappdata}')) then
    Result := CustomMessage('DirUnsafe')
  else if DirExists(Dir) and not IsEmptyDir(Dir) and not IsHubWardenDir(Dir) then
    Result := CustomMessage('DirNotEmpty');
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Dir, Error: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then
    Exit;
  Dir := WizardDirValue;
  Error := CheckInstallDir(Dir);
  if Error <> '' then
  begin
    SuppressibleMsgBox(Error, mbError, MB_OK, IDOK);
    Result := False;
  end
  else if not IsInProgramFiles(Dir) then
    Result := SuppressibleMsgBox(CustomMessage('DirOutsidePF'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDYES) = IDYES;
end;

function RunIcacls(Params: String): Boolean;
var
  Code: Integer;
begin
  Result := Exec(ExpandConstant('{sys}\icacls.exe'), Params, '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  if not Result then
    Log('icacls ' + Params + ' failed, exit code ' + IntToStr(Code));
end;

// Outside Program Files: Administrators own the folder, inherited and extra
// permissions are removed, standard users can only read and run.
function LockDownDir(Dir: String): Boolean;
var
  Q: String;
begin
  Q := AddQuotes(Dir);
  Result := ForceDirectories(Dir)
    and RunIcacls(Q + ' /setowner *S-1-5-32-544 /T /Q')
    and RunIcacls(Q + ' /reset /T /Q')
    and RunIcacls(Q + ' /inheritance:r /grant:r *S-1-5-32-544:(OI)(CI)F *S-1-5-18:(OI)(CI)F *S-1-5-32-545:(OI)(CI)RX /Q');
end;

// Moving an existing install to another folder: remove the old copy first so
// that no files or second uninstall entry are left behind.
function UninstallPreviousCopy(NewDir: String): Boolean;
var
  Uninstaller: String;
  Code: Integer;
begin
  Result := True;
  if (WizardForm.PrevAppDir = '') or (CompareText(RemoveBackslash(NewDir), RemoveBackslash(WizardForm.PrevAppDir)) = 0) then
    Exit;
  if not RegQueryStringValue(HKLM, UninstallKey, 'UninstallString', Uninstaller) then
    Exit;
  Uninstaller := RemoveQuotes(Uninstaller);
  if not FileExists(Uninstaller) then
    Exit;
  Log('Moving HubWarden from ' + WizardForm.PrevAppDir + ' to ' + NewDir);
  Result := Exec(Uninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Dir: String;
begin
  Result := '';
  Dir := ExpandConstant('{app}');
  if not UninstallPreviousCopy(Dir) then
    Result := CustomMessage('OldUninstallFailed')
  else if not IsInProgramFiles(Dir) and not LockDownDir(Dir) then
  begin
    RemoveDir(Dir); // only removed if still empty
    Result := CustomMessage('LockFailed');
  end;
end;
