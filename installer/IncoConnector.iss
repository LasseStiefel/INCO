#ifndef AppVersion
  #error AppVersion must be supplied by Build-Installer.ps1
#endif

[Setup]
AppId={{17031015-262D-4C96-AE36-415448627837}
AppName=Inco Connector
AppVersion={#AppVersion}
AppPublisher=Inco Connector
VersionInfoVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\Inco Connector
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
UninstallDisplayIcon={app}\IncoConnector.Desktop.exe
OutputBaseFilename=IncoConnector-{#AppVersion}-win-x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
#ifdef SignRelease
SignTool=release
SignedUninstaller=yes
SignedUninstallerDir={#SignedUninstallerDir}
#else
SignedUninstaller=no
#endif

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Bootstrapper}"; DestName: "MicrosoftEdgeWebview2Setup.exe"; Flags: dontcopy noencryption

[Icons]
Name: "{userprograms}\Inco Connector"; Filename: "{app}\IncoConnector.Desktop.exe"; WorkingDir: "{app}"

[Run]
Filename: "{app}\IncoConnector.Desktop.exe"; Description: "Launch Inco Connector"; Flags: postinstall nowait skipifsilent unchecked

[Code]
const
  WebView2Key = 'SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}';

function HasWebView2InRoot(RootKey: Integer): Boolean;
var
  VersionText: String;
  Version: Int64;
begin
  Result := RegQueryStringValue(RootKey, WebView2Key, 'pv', VersionText) and
    StrToVersion(VersionText, Version) and (Version <> 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
  InstalledText: String;
  InstalledVersion, IncomingVersion: Int64;
begin
  Result := '';
  if RegQueryStringValue(HKCU64,
    'Software\Microsoft\Windows\CurrentVersion\Uninstall\{17031015-262D-4C96-AE36-415448627837}_is1',
    'DisplayVersion', InstalledText) and StrToVersion(InstalledText, InstalledVersion) and
    StrToVersion('{#AppVersion}', IncomingVersion) then begin
    if ComparePackedVersion(InstalledVersion, IncomingVersion) > 0 then begin
      Result := Format('Inco Connector %s is already installed. Setup %s cannot replace a newer version.', [InstalledText, '{#AppVersion}']);
      Exit;
    end;
  end;

  if HasWebView2InRoot(HKLM32) or HasWebView2InRoot(HKCU) then begin
    Log('Microsoft Edge WebView2 Evergreen Runtime is already installed.');
    Exit;
  end;

  Log('Installing the Microsoft Edge WebView2 Evergreen Runtime.');
  ExtractTemporaryFile('MicrosoftEdgeWebview2Setup.exe');
  if not Exec(ExpandConstant('{tmp}\MicrosoftEdgeWebview2Setup.exe'), '/silent /install',
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then begin
    Result := Format('Could not launch WebView2 Runtime setup (Windows error %d).', [ExitCode]);
    Exit;
  end;
  if not (HasWebView2InRoot(HKLM32) or HasWebView2InRoot(HKCU)) then
    Result := Format('WebView2 Runtime setup did not install the prerequisite (exit code %d). ' +
      'Check your internet connection, or install the Microsoft Edge WebView2 Evergreen Runtime and retry.', [ExitCode]);
end;
