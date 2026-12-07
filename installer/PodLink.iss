; PodLink 安装程序（Inno Setup 7）
; 由 build.ps1 -Installer 调用：先以自包含方式发布到 artifacts\installer-payload，再编译本脚本。
; 本文件需保存为 UTF-8 with BOM。

#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#define AppName      "PodLink"
#define AppPublisher "片道切符"
#define AppExe       "PodLink.exe"
#define Payload      "..\artifacts\installer-payload"

[Setup]
AppId={{464E72DD-71D8-453B-800D-05EB6A23E2BE}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher={#AppPublisher}
AppCopyright=© 2026 {#AppPublisher}
AppComments=让 AirPods 在 Windows 上开盖弹窗、戴上自动连接、摘下暂停
VersionInfoVersion={#AppVersion}
VersionInfoCompany={#AppPublisher}
VersionInfoCopyright=© 2026 {#AppPublisher}
VersionInfoDescription={#AppName} 安装程序
VersionInfoProductName={#AppName}

; 默认按当前用户安装（无需管理员）；安装向导中可改为为所有用户安装，也可自选安装位置
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DefaultGroupName={#AppName}
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041

OutputDir=..\dist
OutputBaseFilename={#AppName}-Setup-{#AppVersion}
SetupIconFile=..\src\PodLink.App\Assets\PodLink.ico
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppName}
Compression=lzma2/ultra64
SolidCompression=yes
LZMAUseSeparateProcess=yes

; 外观：现代风格，跟随系统深浅色；欢迎页显示品牌侧图（含发布者署名）
WizardStyle=modern dynamic
DisableWelcomePage=no
WizardImageFile=art\wizard-164x314.bmp,art\wizard-192x386.bmp,art\wizard-246x459.bmp,art\wizard-328x604.bmp,art\wizard-410x797.bmp
WizardSmallImageFile=art\small-55.bmp,art\small-69.bmp,art\small-83.bmp,art\small-110.bmp,art\small-138.bmp

; 系统语言能匹配时不弹语言选择框
ShowLanguageDialog=auto

[Languages]
Name: "chs"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "autostart"; Description: "开机时自动启动（推荐）"; GroupDescription: "其他选项："
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#Payload}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"; Comment: "AirPods 无感连接"
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#AppExe}"; Tasks: desktopicon

[Registry]
; 与程序内「开机自动启动」开关使用同一个值
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "{#AppName}"; \
  ValueData: """{app}\{#AppExe}"" --background"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "立即启动 {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; 程序目录下的设置、日志与诊断报告；以及程序目录不可写时使用的备用数据目录
Type: filesandordirs; Name: "{app}\data"
Type: filesandordirs; Name: "{localappdata}\{#AppName}"

[Code]
procedure StopRunningApp();
var
  ResultCode: Integer;
begin
  // 覆盖安装或卸载前先结束正在运行的 PodLink（其托盘进程会占用文件）
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/f /im {#AppExe}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(400);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  StopRunningApp();
  Result := '';
end;

function InitializeUninstall(): Boolean;
begin
  StopRunningApp();
  Result := True;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  // 程序内开关写入的开机启动项也一并清除
  if CurUninstallStep = usPostUninstall then
    RegDeleteValue(HKEY_CURRENT_USER, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#AppName}');
end;
