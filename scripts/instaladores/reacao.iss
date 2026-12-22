; Instalador do Reação para Windows. Chamado pelo gerar.sh, que passa Versao, Programa e Saida.

[Setup]
; O AppId não muda entre versões: é por ele que a versão nova atualiza a instalada.
AppId={{B4A0D9F5-6E0B-4E0C-9C53-2F1D7C9A8E41}
AppName=Reação
AppVersion={#Versao}
AppPublisher=Projeto Reação
AppPublisherURL=https://github.com/Jaiones/REACAO
; Instala na conta do usuário, sem pedir senha de administrador.
PrivilegesRequired=lowest
DefaultDirName={autopf}\Reacao
DisableProgramGroupPage=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.14393
LicenseFile=..\..\LICENSE
UninstallDisplayIcon={app}\Reacao.exe
SetupIconFile=..\..\src\Reacao.App\Assets\Icones\programa.ico
; Avisa o Explorer do tipo .reacao registrado abaixo.
ChangesAssociations=yes
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
OutputDir={#Saida}
OutputBaseFilename=Reacao-{#Versao}-win-x64

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Programa}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "..\..\src\Reacao.App\Assets\Icones\arquivo.ico"; DestDir: "{app}"; Flags: ignoreversion

[Registry]
; Duplo clique no .reacao abre o programa.
Root: HKA; Subkey: "Software\Classes\.reacao"; ValueType: string; ValueData: "Reacao.Projeto"; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKA; Subkey: "Software\Classes\Reacao.Projeto"; ValueType: string; ValueData: "Projeto do Reação"; Flags: uninsdeletekey
Root: HKA; Subkey: "Software\Classes\Reacao.Projeto\DefaultIcon"; ValueType: string; ValueData: "{app}\arquivo.ico"
Root: HKA; Subkey: "Software\Classes\Reacao.Projeto\shell\open\command"; ValueType: string; ValueData: """{app}\Reacao.exe"" ""%1"""

[Icons]
Name: "{autoprograms}\Reação"; Filename: "{app}\Reacao.exe"
Name: "{autodesktop}\Reação"; Filename: "{app}\Reacao.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\Reacao.exe"; Description: "{cm:LaunchProgram,Reação}"; Flags: nowait postinstall skipifsilent
