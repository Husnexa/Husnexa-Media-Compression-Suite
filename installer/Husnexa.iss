; Husnexa installer (Inno Setup 6.3 or newer).
; Build it with:  .\scripts\build.ps1 -Installer
; The script publishes the app first, so ..\publish must already exist.

#if Ver < EncodeVer(6,3,0)
  #error Husnexa needs Inno Setup 6.3 or newer: https://jrsoftware.org/isdl.php
#endif

#define AppName      "Husnexa - Media Compression Suite"
#define AppExeName   "Husnexa - Media Compression Suite.exe"
#define PublishedExe "Husnexa.exe"
#define PublishDir   "..\publish\Installed"
#define NoticesDir   "..\publish\Husnexa"
#define Maker        "M.Husnan"

; build.ps1 and CI pass /DAppVersion=...; this is only the fallback for the IDE.
#ifndef AppVersion
  #define AppVersion "1.0.2"
#endif

[Setup]
; Keep this GUID forever: it is how a new installer recognises an older install and upgrades it.
AppId={{444845C4-5F68-4BB8-AACC-8EE84B067307}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher={#Maker}
AppCopyright=Copyright (C) 2026 {#Maker}

DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes

; Installs for the current user without an admin prompt; the user may still choose "all users".
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

OutputDir=..\dist
; No spaces: GitHub would turn them into dots, and the README names this exact file
OutputBaseFilename=Husnexa-Media-Compression-Suite-Setup-{#AppVersion}
SetupIconFile=..\Assets\icon.ico
UninstallDisplayIcon={app}\{#AppExeName}
UninstallDisplayName={#AppName}

Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes

WizardStyle=modern
WizardSizePercent=120
ShowLanguageDialog=no

VersionInfoVersion={#AppVersion}
VersionInfoCompany={#Maker}
VersionInfoDescription={#AppName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked

[Files]
; .NET is inside the exe; FFmpeg, FFprobe and MediaInfo sit in "tools" beside it.
Source: "{#PublishDir}\{#PublishedExe}"; DestDir: "{app}"; DestName: "{#AppExeName}"; Flags: ignoreversion
Source: "..\Assets\ffmpeg\ffmpeg.exe";       DestDir: "{app}\tools"; Flags: ignoreversion
Source: "..\Assets\ffmpeg\ffprobe.exe";      DestDir: "{app}\tools"; Flags: ignoreversion
Source: "..\Assets\mediainfo\MediaInfo.exe"; DestDir: "{app}\tools"; Flags: ignoreversion
; Licence texts for FFmpeg and MediaInfo (build.ps1 fills in the exact FFmpeg version)
Source: "{#NoticesDir}\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE.GPLv3.txt"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#AppName}"; Filename: "{app}\{#AppExeName}"
Name: "{group}\Uninstall {#AppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExeName}"; Description: "Start {#AppName}"; Flags: nowait postinstall skipifsilent

[Registry]
; The app itself adds "Compress with Husnexa" to the Explorer right-click menu when the user
; switches it on. These lines only make the uninstaller remove those keys again: one line for
; every extension in Core\Media.cs.
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.mp4\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.mov\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.mkv\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.avi\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.webm\shell\HusnexaCompress"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.m4v\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.wmv\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.jpg\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.jpeg\shell\HusnexaCompress"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.png\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.mp3\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.wav\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.m4a\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.flac\shell\HusnexaCompress"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.flv\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.ts\shell\HusnexaCompress";   Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.3gp\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.bmp\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.webp\shell\HusnexaCompress"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.tif\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.tiff\shell\HusnexaCompress"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.aac\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.ogg\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.opus\shell\HusnexaCompress"; Flags: dontcreatekey uninsdeletekey
Root: HKCU; Subkey: "Software\Classes\SystemFileAssociations\.wma\shell\HusnexaCompress";  Flags: dontcreatekey uninsdeletekey

[UninstallDelete]
; Settings, presets and history in %APPDATA%\Husnexa are deliberately left in place.
; %LOCALAPPDATA%\Husnexa is not touched either: other Husnexa apps keep their data there.
Type: filesandordirs; Name: "{app}"
Type: filesandordirs; Name: "{localappdata}\Husnexa - Media Compression Suite"
Type: filesandordirs; Name: "{%TEMP}\.net\Husnexa - Media Compression Suite"
Type: filesandordirs; Name: "{%TEMP}\Husnexa - Media Compression Suite Update"

[Code]
function InitializeSetup(): Boolean;
var
  Win: TWindowsVersion;
begin
  GetWindowsVersionEx(Win);
  Result := Win.Major >= 10;
  if not Result then
    MsgBox('{#AppName} needs Windows 10 or newer.', mbError, MB_OK);
end;
