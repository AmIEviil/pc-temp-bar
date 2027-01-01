; Compilar: ISCC.exe instalador\PCTempBar.iss  (antes, dotnet publish; ver README)
; La versión sale del exe: se cambia solo en PCTempBar.csproj.
#define Version RemoveFileExt(GetVersionNumbersString("..\dist\PCTempBar.exe"))

[Setup]
AppId=PCTempBar
AppName=PC Temp Bar
AppVersion={#Version}
AppPublisher=PC Temp Bar
; Carpeta fija: la app corre como administrador, así que nadie sin permisos debe poder cambiar el exe.
DefaultDirName={commonpf64}\PCTempBar
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0
CloseApplications=no
OutputDir=..\dist-setup
OutputBaseFilename=PCTempBar-Setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "es"; MessagesFile: "compiler:Languages\Spanish.isl"

[Tasks]
Name: "pawnio"; Description: "Instalar el driver PawnIO (necesario para la temperatura de la CPU)"; GroupDescription: "Componentes necesarios:"; Check: FaltaPawnIO

[Files]
Source: "..\dist\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs
Source: "licencias.txt"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion
Source: "PawnIO_setup.exe"; Flags: dontcopy
Source: "tarea.ps1"; Flags: dontcopy

[Icons]
Name: "{autoprograms}\PC Temp Bar"; Filename: "{app}\PCTempBar.exe"

[UninstallDelete]
Type: filesandordirs; Name: "{app}\actualizacion"

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/f /im PCTempBar.exe"; Flags: runhidden; RunOnceId: "Cerrar"
Filename: "{sys}\schtasks.exe"; Parameters: "/delete /tn PCTempBar /f"; Flags: runhidden; RunOnceId: "Tarea"

[Code]
function FaltaPawnIO: Boolean;
begin
  Result := not RegKeyExists(HKLM64, 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\PawnIO');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im PCTempBar.exe', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Sleep(500);
  Result := '';
end;

var
  Reiniciar: Boolean;

function NeedRestart: Boolean;
begin
  Result := Reiniciar;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep <> ssPostInstall then exit;

  if WizardIsTaskSelected('pawnio') then
  begin
    WizardForm.StatusLabel.Caption := 'Instalando el driver PawnIO...';
    ExtractTemporaryFile('PawnIO_setup.exe');
    if not Exec(ExpandConstant('{tmp}\PawnIO_setup.exe'), '-install -silent', '', SW_HIDE, ewWaitUntilTerminated, Code) then
      Code := -1;
    Reiniciar := Code = 3010;
    if (Code <> 0) and (Code <> 3010) then
      SuppressibleMsgBox('No se pudo instalar el driver PawnIO (código ' + IntToStr(Code) + ').' + #13#10 +
        'La app funcionará, pero sin la temperatura de la CPU.', mbError, MB_OK, IDOK);
  end;

  WizardForm.StatusLabel.Caption := 'Configurando el inicio con Windows...';
  ExtractTemporaryFile('tarea.ps1');
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      ExpandConstant('-NoProfile -ExecutionPolicy Bypass -File "{tmp}\tarea.ps1" -Exe "{app}\PCTempBar.exe"'),
      '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
    SuppressibleMsgBox('PC Temp Bar quedó instalada, pero no se pudo configurar su inicio con Windows.' + #13#10 +
      'Puedes abrirla desde el menú Inicio.', mbError, MB_OK, IDOK);
end;
