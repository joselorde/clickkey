#define AppName "ClickKey"
#define AppVersion "2.0.0"
[Setup]
; O mesmo AppId da v02: a 2.0 instala-se por cima e mantém as definições.
AppId={{36C0F363-CA12-47BF-9F5D-61ABEA5F5B11}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
VersionInfoVersion={#AppVersion}
AppPublisher=ClickKey — aplicação independente
DefaultDirName={localappdata}\Programs\ClickKey
DefaultGroupName=ClickKey
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.22000
OutputDir=..\entrega
OutputBaseFilename=ClickKey_Instalar_v03
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
SetupIconFile=..\src\ClickKey\Assets\ClickKey.ico
LicenseFile=..\LICENSE.txt
InfoAfterFile=..\LEIA-ME.txt
UninstallDisplayIcon={app}\ClickKey_Orange_v02.ico
CloseApplications=yes
RestartApplications=no
SetupLogging=yes

[Languages]
Name: "portuguese"; MessagesFile: "compiler:Languages\Portuguese.isl"

[Tasks]
Name: "desktopicon"; Description: "Criar um atalho no ambiente de trabalho"; Flags: unchecked

[InstallDelete]
; Pacote de código da versão anterior (substituído pelo da v03).
Type: files; Name: "{app}\ClickKey_Codigo_v02.zip"

[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\ClickKey"; Filename: "{app}\ClickKey.exe"; IconFilename: "{app}\ClickKey_Orange_v02.ico"
Name: "{group}\Guia do ClickKey"; Filename: "{app}\LEIA-ME.txt"
Name: "{autodesktop}\ClickKey"; Filename: "{app}\ClickKey.exe"; IconFilename: "{app}\ClickKey_Orange_v02.ico"; Tasks: desktopicon

[Run]
Filename: "{app}\ClickKey.exe"; Description: "Abrir o ClickKey"; Flags: nowait postinstall skipifsilent
