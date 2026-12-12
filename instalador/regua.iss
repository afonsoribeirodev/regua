#ifndef Versao
  #define Versao "1.0.0"
#endif

[Setup]
AppId={{6E0B6D0B-6E5F-4F0C-9C1E-52A1D6C7B3F4}
AppName=Régua
AppVersion={#Versao}
AppPublisher=Afonso Ribeiro
AppPublisherURL=https://github.com/afonsoribeirodev/regua
DefaultDirName={autopf}\Regua
DefaultGroupName=Régua
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\src\Regua\Assets\regua.ico
UninstallDisplayIcon={app}\Regua.exe
OutputDir=..\saida
OutputBaseFilename=Regua-Instalar
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "pt"; MessagesFile: "compiler:Languages\Portuguese.isl"

[Tasks]
Name: "desktop"; Description: "{cm:CreateDesktopIcon}"

[Files]
Source: "..\dist\Regua.exe"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Régua"; Filename: "{app}\Regua.exe"
Name: "{autodesktop}\Régua"; Filename: "{app}\Regua.exe"; Tasks: desktop

[Run]
Filename: "{app}\Regua.exe"; Description: "{cm:LaunchProgram,Régua}"; Flags: nowait postinstall skipifsilent
; Numa atualização automática, volta a abrir como estava.
Filename: "{app}\Regua.exe"; Flags: nowait; Check: Abrir('janela')
Filename: "{app}\Regua.exe"; Parameters: "--bandeja"; Flags: nowait; Check: Abrir('bandeja')

[UninstallRun]
Filename: "{app}\Regua.exe"; Parameters: "--sair"; Flags: runhidden; RunOnceId: "Sair"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Regua"; Flags: uninsdeletevalue dontcreatekey

[Code]
function Abrir(Modo: String): Boolean;
begin
  Result := WizardSilent and (ExpandConstant('{param:ABRIR|}') = Modo);
end;

// Ao atualizar, a cópia aberta repõe o som e fecha antes de ser substituída.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  if FileExists(ExpandConstant('{app}\Regua.exe')) then
  begin
    Exec(ExpandConstant('{app}\Regua.exe'), '--sair', '', SW_HIDE, ewWaitUntilTerminated, Code);
    // O Windows pode demorar um instante a largar o ficheiro.
    Sleep(1000);
  end;
  Result := '';
end;
