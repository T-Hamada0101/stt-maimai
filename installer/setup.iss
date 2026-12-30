[Setup]
AppId=stt-maimai
AppName=stt-maimai
AppVersion={#AppVersion}
DefaultDirName={localappdata}\Programs\stt-maimai
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
DisableProgramGroupPage=yes
OutputDir=..\.local\dist
OutputBaseFilename=stt-maimai-Setup
SetupIconFile=..\src\Desktop\Maimai.Desktop.VoiceInput\Assets\app.ico
UninstallDisplayIcon={app}\Maimai.exe
Compression=lzma2/fast
SolidCompression=yes
AppMutex=Local\Maimai.VoiceInputIME.Host,Local\stt-maimai.update,Local\stt-maimai.check
CloseApplications=no

[Languages]
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"

[Tasks]
Name: "startup"; Description: "Windows へのサインイン時に起動する"; Flags: unchecked

[Files]
Source: "..\.local\package\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[InstallDelete]
; 0.3.1 の上書きインストールでは廃止した同梱ファイルだけを除去する。
Type: files; Name: "{app}\speech\vulkan\ggml-vulkan.dll"
Type: dirifempty; Name: "{app}\speech\vulkan"
Type: files; Name: "{app}\speech\speech.exe"

[Icons]
Name: "{userprograms}\stt-maimai"; Filename: "{app}\Maimai.exe"; WorkingDir: "{app}"
Name: "{userstartup}\stt-maimai"; Filename: "{app}\Maimai.exe"; WorkingDir: "{app}"; Tasks: startup

[Run]
Filename: "{app}\Maimai.exe"; Description: "stt-maimai を起動する"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\pending.pkg"
Type: files; Name: "{app}\pending.tmp"
Type: files; Name: "{app}\previous.bak"
Type: files; Name: "{app}\next.tmp"
Type: files; Name: "{app}\update-error.log"
