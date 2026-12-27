#define Product "Win SnipMark"
#define Exe "ScreenshotTool.exe"
#define NumericVersion GetFileVersion(Payload + "\" + Exe)
#ifdef TestId
  #define Identity "WinSnipMark-Test-" + TestId
  #define Shortcut Identity
  #define RunKey "Software\" + Identity
  #define MutexName "Local\" + Identity
#else
  #define Identity "WinSnipMark"
  #define Shortcut Product
  #define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"
  #define MutexName "Local\ScreenshotTool.Instance"
#endif

[Setup]
AppId={#Identity}
AppName={#Product}
AppVersion={#ReleaseVersion}
AppPublisher=partynever3nd
AppPublisherURL=https://github.com/partynever3nd/win-snipmark
VersionInfoVersion={#NumericVersion}
VersionInfoProductVersion={#NumericVersion}
VersionInfoProductTextVersion={#ReleaseVersion}
VersionInfoDescription=Win SnipMark Setup
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
PrivilegesRequired=lowest
DefaultDirName={localappdata}\Programs\{#Shortcut}
DisableDirPage=yes
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\{#Exe}
UninstallDisplayName={#Shortcut}
SetupIconFile=..\src\ScreenshotTool.App\ScreenshotTool.ico
WizardStyle=modern
AppMutex={#MutexName}
CloseApplications=no
RestartApplications=no
OutputBaseFilename={#Identity}-{#ReleaseVersion}-win-x64-Setup
#ifdef TestId
Compression=none
#else
Compression=lzma2/fast
SolidCompression=yes
#endif

[Languages]
Name: "zh"; MessagesFile: "compiler:Default.isl,..\.tools\zh.isl"

[Messages]
SetupAppRunningError=Win SnipMark 正在运行。请先保存正在编辑的截图，右键托盘图标选择“退出”，然后点击“确定”继续安装。%n%n如果使用便携版，也需要先退出。
UninstallAppRunningError=请先保存正在编辑的截图，右键 Win SnipMark 托盘图标选择“退出”，然后点击“确定”继续卸载。
ConfirmUninstall=是否卸载 %1？%n%n将保留截图、设置和保存历史。

[Tasks]
Name: "desktopicon"; Description: "在桌面创建快捷方式"; Flags: unchecked

[Files]
Source: "{#Payload}\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\Licenses\*"; DestDir: "{app}\Licenses"; Flags: ignoreversion
Source: "{#Payload}\{#Exe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\{#Shortcut}"; Filename: "{app}\{#Exe}"
Name: "{userdesktop}\{#Shortcut}"; Filename: "{app}\{#Exe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#Exe}"; Description: "启动 Win SnipMark"; Flags: postinstall nowait skipifsilent

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Installed, Incoming: Int64;
  Target: String;
  Probe: TFileStream;
begin
  Result := '';
  Target := ExpandConstant('{app}\{#Exe}');
  if not RegKeyExists(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Identity}_is1') and
     (FileExists(Target) or FileExists(ExpandConstant('{app}\README.md')) or
      DirExists(ExpandConstant('{app}\Licenses'))) then
  begin
    Result := '安装目录中已有同名文件或许可目录，请先移走原文件，再重新安装。';
    exit;
  end;
  if FileExists(Target) then
  begin
    if GetPackedVersion(Target, Installed) and StrToVersion('{#NumericVersion}', Incoming) then
      if ComparePackedVersion(Installed, Incoming) > 0 then
        Result := '已安装更新版本。若要回退，请先卸载当前版本，设置与截图会保留。';
    { Reject a locked executable before changing any companion files. }
    try
      Probe := TFileStream.Create(Target, fmOpenRead or fmShareExclusive);
      Probe.Free;
    except
      Result := '程序文件正在使用中。请先退出 Win SnipMark，稍后重新安装。';
    end;
  end;
end;

procedure CurUninstallStepChanged(Step: TUninstallStep);
var
  Value, Target: String;
begin
  if Step <> usPostUninstall then exit;
  Target := ExpandConstant('{app}\{#Exe}');
  if RegQueryStringValue(HKCU, '{#RunKey}', 'ScreenshotTool', Value) then
    if (CompareText(Value, Target) = 0) or (CompareText(Value, '"' + Target + '"') = 0) then
      RegDeleteValue(HKCU, '{#RunKey}', 'ScreenshotTool');
end;
