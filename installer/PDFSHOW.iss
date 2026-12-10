; PDFSHOW installer (Inno Setup 6)
; Built by the GitHub Actions release workflow:  iscc /DAppVersion=0.1.0 installer\PDFSHOW.iss

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

[Setup]
AppId={{4D180EF4-1EA6-4AD4-9A15-EBCD0D6C4ABC}
AppName=PDFSHOW
AppVersion={#AppVersion}
AppPublisher=Daniel Nunes
AppPublisherURL=https://github.com/NunesDanielPT/PDFSHOW
AppSupportURL=https://github.com/NunesDanielPT/PDFSHOW/issues
AppUpdatesURL=https://github.com/NunesDanielPT/PDFSHOW/releases
DefaultDirName={autopf}\PDFSHOW
DefaultGroupName=PDFSHOW
DisableProgramGroupPage=yes
OutputDir=..\dist
OutputBaseFilename=PDFSHOW-Setup-{#AppVersion}
SetupIconFile=..\src\PdfShow\Assets\pdfshow.ico
UninstallDisplayIcon={app}\PDFSHOW.exe
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequiredOverridesAllowed=dialog
CloseApplications=yes
RestartApplications=yes
WizardStyle=modern
ChangesAssociations=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "portuguese"; MessagesFile: "compiler:Languages\Portuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "assocplaylist"; Description: "Open .pdfshow playlists with PDFSHOW"; GroupDescription: "File associations:"
Name: "firewall"; Description: "Allow OSC / HTTP remote control through Windows Firewall"; GroupDescription: "Network:"; Check: IsAdminInstallMode

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\PDFSHOW"; Filename: "{app}\PDFSHOW.exe"
Name: "{autodesktop}\PDFSHOW"; Filename: "{app}\PDFSHOW.exe"; Tasks: desktopicon

[Registry]
; .pdfshow playlists
Root: HKA; Subkey: "Software\Classes\.pdfshow"; ValueType: string; ValueName: ""; ValueData: "PDFSHOW.Playlist"; Flags: uninsdeletevalue; Tasks: assocplaylist
Root: HKA; Subkey: "Software\Classes\PDFSHOW.Playlist"; ValueType: string; ValueName: ""; ValueData: "PDFSHOW Playlist"; Flags: uninsdeletekey; Tasks: assocplaylist
Root: HKA; Subkey: "Software\Classes\PDFSHOW.Playlist\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\PDFSHOW.exe,0"; Tasks: assocplaylist
Root: HKA; Subkey: "Software\Classes\PDFSHOW.Playlist\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\PDFSHOW.exe"" ""%1"""; Tasks: assocplaylist
; "Open with → PDFSHOW" for PDFs (does not steal the default PDF app)
Root: HKA; Subkey: "Software\Classes\Applications\PDFSHOW.exe\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\PDFSHOW.exe"" ""%1"""; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Applications\PDFSHOW.exe\SupportedTypes"; ValueType: string; ValueName: ".pdf"; ValueData: ""
Root: HKA; Subkey: "Software\Classes\.pdf\OpenWithProgids"; ValueType: none; ValueName: "PDFSHOW.Pdf"; Flags: uninsdeletevalue
Root: HKA; Subkey: "Software\Classes\PDFSHOW.Pdf\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\PDFSHOW.exe"" ""%1"""; Flags: uninsdeletekey

[Run]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""PDFSHOW"" dir=in action=allow program=""{app}\PDFSHOW.exe"" enable=yes"; Flags: runhidden; Tasks: firewall
Filename: "{app}\PDFSHOW.exe"; Description: "{cm:LaunchProgram,PDFSHOW}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""PDFSHOW"""; Flags: runhidden; RunOnceId: "DelFirewall"
