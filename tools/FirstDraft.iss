; Build with tools/build-windows-installer.ps1 and Inno Setup 7.
[Setup]
AppId=DotterelDesign.FirstDraft
AppName=First Draft
AppVersion={#AppVersion}
AppPublisher=Jamie Wilson
AppPublisherURL=https://github.com/dottereldesign/first-draft
AppUpdatesURL=https://github.com/dottereldesign/first-draft/releases/latest
VersionInfoVersion={#AppVersion}
VersionInfoDescription=First Draft Setup
VersionInfoCompany=Jamie Wilson
DefaultDirName={localappdata}\Programs\First Draft
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
AppMutex=Local\MusicLabPersonal
RestartApplications=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=no
AllowNoIcons=yes
WizardStyle=modern dynamic
SetupIconFile={#PublishDir}\assets\FirstDraft.ico
WizardImageFile={#PublishDir}\assets\FirstDraft-dark.png
WizardSmallImageFile={#PublishDir}\assets\FirstDraft-dark.png
UninstallDisplayIcon={app}\FirstDraft.exe
Compression=lzma2/normal
SolidCompression=yes
OutputDir=..\artifacts
OutputBaseFilename=FirstDraft-{#AppVersion}-Setup-x64

[Messages]
WelcomeLabel1=Welcome to First Draft
WelcomeLabel2=Write lyrics, record takes and export demos on this PC.%n%nSetup installs First Draft for your Windows account. If Microsoft Edge WebView2 is missing, Setup will need an internet connection to install it.%n%nYour songs and recordings stay in your separate library when you update or uninstall.

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[InstallDelete]
; Remove only superseded bundled files from the previous installer.
Type: files; Name: "{app}\mobile\PocketStudio.apk"
Type: files; Name: "{app}\docs\COLLAB_VOICE.md"
Type: files; Name: "{app}\docs\STUDIO_AUDIT.md"

[Files]
Source: "{#WebViewSetup}"; Flags: dontcopy
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,Install.ps1"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{userprograms}\First Draft"; Filename: "{app}\FirstDraft.exe"; WorkingDir: "{app}"; Check: not WizardNoIcons
Name: "{userdesktop}\First Draft"; Filename: "{app}\FirstDraft.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\FirstDraft.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,First Draft}"; Flags: nowait postinstall skipifsilent

[Code]
procedure InitializeWizard;
var
  Size: Integer;
begin
  // Keep the app icon square on the tall welcome and finish panels.
  Size := WizardForm.WizardBitmapImage.Width;
  WizardForm.WizardBitmapImage.SetBounds(0, (WizardForm.WizardBitmapImage.Height - Size) div 2, Size, Size);
  WizardForm.WizardBitmapImage2.SetBounds(0, (WizardForm.WizardBitmapImage2.Height - Size) div 2, Size, Size);
end;

function HasWebView2(Root: Integer): Boolean;
var
  Version: String;
begin
  Result := RegQueryStringValue(Root, 'Software\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}', 'pv', Version)
    and (StrToIntDef(Copy(Version, 1, Pos('.', Version) - 1), 0) > 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if HasWebView2(HKLM32) or HasWebView2(HKCU) then Exit;
  WizardForm.PreparingLabel.Caption := 'Installing Microsoft Edge WebView2...';
  ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
  if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install', '', SW_HIDE, ewWaitUntilTerminated, ExitCode)
     or not (HasWebView2(HKLM32) or HasWebView2(HKCU)) then
    Result := 'First Draft needs Microsoft Edge WebView2. Check your connection and retry, or install the Evergreen Runtime from https://developer.microsoft.com/microsoft-edge/webview2/ and run Setup again.';
end;
