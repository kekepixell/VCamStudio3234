; Instalador de VCam Studio (Inno Setup 6)
#define AppName "VCam Studio"
#define AppVersion "0.2.0"
#define ClsidKey "SOFTWARE\Classes\CLSID\{{7B3E5A10-8C2D-4F6B-9A41-2D5E6C7F8A90}"

[Setup]
AppId={{B7E1D3A4-5C2F-4E8B-9D61-3A7F0C2E8B15}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=VCam Studio
DefaultDirName={autopf}\VCamStudio
DefaultGroupName={#AppName}
OutputDir=Output
OutputBaseFilename=VCamStudio-Setup
Compression=lzma2
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
SetupIconFile=..\app\VCamStudio.App\Assets\app.ico
UninstallDisplayIcon={app}\VCamStudio.exe
WizardStyle=modern
DisableProgramGroupPage=yes

[Languages]
Name: "spanish"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "desktopicon"; Description: "Crear un icono en el escritorio"; GroupDescription: "Iconos adicionales:"

[Dirs]
; Carpeta de registros: el servicio Frame Server (LocalService) también debe poder escribir en ella
Name: "{commonappdata}\VCamStudio"; Permissions: everyone-modify

[Files]
Source: "..\dist\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\VCam Studio"; Filename: "{app}\VCamStudio.exe"
Name: "{autodesktop}\VCam Studio"; Filename: "{app}\VCamStudio.exe"; Tasks: desktopicon

[Registry]
; Registro COM del origen de cámara virtual (lo carga el servicio Frame Server de Windows)
Root: HKLM; Subkey: "{#ClsidKey}"; ValueType: string; ValueData: "VCam Studio Source"; Flags: uninsdeletekey
Root: HKLM; Subkey: "{#ClsidKey}\InprocServer32"; ValueType: string; ValueData: "{app}\VCamSource.dll"; Flags: uninsdeletekey
Root: HKLM; Subkey: "{#ClsidKey}\InprocServer32"; ValueType: string; ValueName: "ThreadingModel"; ValueData: "Both"

[Run]
Filename: "{app}\VCamStudio.exe"; Description: "Abrir VCam Studio"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\net.exe"; Parameters: "stop FrameServer"; Flags: runhidden; RunOnceId: "StopFrameServer"

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  rc: Integer;
begin
  { Frame Server puede tener cargado el DLL anterior: se detiene (Windows lo reinicia solo al usar una cámara) }
  Exec(ExpandConstant('{sys}\net.exe'), 'stop FrameServer', '', SW_HIDE, ewWaitUntilTerminated, rc);
  Result := '';
end;
