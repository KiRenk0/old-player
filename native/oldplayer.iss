#ifndef AppVersion
  #error AppVersion must be defined
#endif
#ifndef SourceDir
  #error SourceDir must be defined
#endif
#ifndef OutDir
  #error OutDir must be defined
#endif
#ifndef MarkerFile
  #error MarkerFile must be defined
#endif

[Setup]
AppId={{8E3F6B4A-9D5E-4B1C-8A27-4E9B0D3F16A2}}
AppName=Old Player
AppVersion={#AppVersion}
AppPublisher=KiRenk0
AppPublisherURL=https://github.com/KiRenk0/old-player
AppSupportURL=https://github.com/KiRenk0/old-player/issues
DefaultDirName={autopf}\Old Player
DefaultGroupName=Old Player
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
LicenseFile=..\LICENSE
SetupIconFile=..\windows\OldPlayer.App\icon.ico
UninstallDisplayIcon={app}\OldPlayer.exe
OutputDir={#OutDir}
OutputBaseFilename=OldPlayer-{#AppVersion}-win-x64-setup
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
english.DesktopIconTask=Create a desktop shortcut
chinesesimplified.DesktopIconTask=创建桌面快捷方式
english.FileAssocTask=Register in Windows "Open with" for audio files
chinesesimplified.FileAssocTask=注册音频文件“打开方式”关联

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIconTask}"; GroupDescription: "{cm:AdditionalIcons}"
Name: "fileassoc"; Description: "{cm:FileAssocTask}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#MarkerFile}"; DestDir: "{app}"; DestName: ".installed"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Old Player\Old Player"; Filename: "{app}\OldPlayer.exe"
Name: "{autoprograms}\Old Player\{cm:UninstallProgram,Old Player}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Old Player"; Filename: "{app}\OldPlayer.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\OldPlayer.exe"; Parameters: "--register-assoc"; Flags: runhidden waituntilterminated; Tasks: fileassoc
Filename: "{app}\OldPlayer.exe"; Description: "{cm:LaunchProgram,Old Player}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{app}\OldPlayer.exe"; Parameters: "--unregister-assoc"; Flags: runhidden waituntilterminated; RunOnceId: "UnregisterAssoc"
