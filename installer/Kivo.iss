[Setup]
AppId=Kivo.Desktop
AppName=Kivo
AppVersion=0.12.2
AppPublisher=Kivo
DefaultDirName={localappdata}\Programs\Kivo
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.26100
SetupIconFile=..\src\Desktop\Kivo.ico
UninstallDisplayIcon={app}\Kivo.exe
WizardStyle=modern
OutputDir=..\bin
OutputBaseFilename=Kivo-Setup-0.12.2-x64
Compression=lzma2/fast
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
UsePreviousTasks=no

[Languages]
Name: "zh"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "startup"; Description: "登录 Windows 时在托盘启动 Kivo"; GroupDescription: "启动选项"; Check: NewInstall
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "快捷方式"; Flags: unchecked

[Files]
Source: "..\bin\Stable\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"

[Icons]
Name: "{userprograms}\Kivo"; Filename: "{app}\Kivo.exe"
Name: "{userdesktop}\Kivo"; Filename: "{app}\Kivo.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Kivo"; ValueType: string; ValueData: """{app}\Kivo.exe"" --background"; Tasks: startup; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "Kivo"; Flags: uninsdeletevalue dontcreatekey

[Run]
Filename: "{app}\Kivo.exe"; Description: "启动 Kivo"; Flags: postinstall nowait skipifsilent

[UninstallRun]
Filename: "{app}\Kivo.exe"; Parameters: "--quit"; Flags: skipifdoesntexist waituntilterminated; RunOnceId: "StopKivo"

[Code]
function NewInstall: Boolean;
begin
  Result := not RegKeyExists(HKCU,'Software\Microsoft\Windows\CurrentVersion\Uninstall\Kivo.Desktop_is1');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var Code: Integer;
begin
  Result := '';
  if not NewInstall and FileExists(ExpandConstant('{app}\Kivo.exe')) then begin
    Exec(ExpandConstant('{app}\Kivo.exe'), '--quit', '', SW_HIDE, ewWaitUntilTerminated, Code);
    Sleep(800);
  end;
end;

















