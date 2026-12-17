; YCBox 安装版（Inno Setup 7，简体中文是它自带的官方语言）。由 installer/build-installer.ps1 调用，不要直接编译：
;   ISCC.exe /DAppVersion=1.2.3 /DSourceDir=<程序目录> /DChineseIsl=<ChineseSimplified.isl> /O<输出目录> YCBox.iss
;
; 安装版和便携版是同一套程序文件：
; - 装到 Program Files\YCBox。YCBox 本身以管理员身份运行，所以数据照样放在程序文件夹的 Data、工具放在 Tools。
; - 检查更新时下载的是同一个 zip，直接覆盖程序文件夹；YCBox 启动时把“应用和功能”里登记的版本号改成当前版本。
; - 卸载时删掉程序文件（包括以后更新带进来的），Data 和 Tools 默认保留，用户可以选择一起删除。

#ifndef AppVersion
  #error 需要 /DAppVersion=版本号
#endif
#ifndef SourceDir
  #error 需要 /DSourceDir=程序目录
#endif
#ifndef ChineseIsl
  #error 需要 /DChineseIsl=简体中文语言文件
#endif

[Setup]
; 固定不变：升级安装、卸载、YCBox 同步版本号都靠它找到同一条登记
AppId={{6C1D8F7A-2B4E-4E8B-9C35-7A1F0D2E5B93}
AppName=YCBox
AppVersion={#AppVersion}
AppVerName=YCBox {#AppVersion}
AppPublisher=Lewis
AppPublisherURL=https://github.com/Lewis-Lian/YCBox
AppSupportURL=https://github.com/Lewis-Lian/YCBox/issues
AppUpdatesURL=https://github.com/Lewis-Lian/YCBox/releases
AppCopyright=Copyright (c) 2026 Lewis
VersionInfoVersion={#AppVersion}
VersionInfoCompany=Lewis
VersionInfoDescription=YCBox 安装程序
DefaultDirName={autopf}\YCBox
DefaultGroupName=YCBox
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\YCBox.exe
UninstallDisplayName=YCBox
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=6.1sp1
WizardStyle=modern
SetupIconFile=..\src\YCBox.App\Assets\ycbox.ico
OutputBaseFilename=YCBox-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
LicenseFile=..\LICENSE

[Languages]
; 自带的英文打底，简体中文覆盖（语言文件比编译器旧时，缺的几句显示英文，不会编译失败）
Name: "chs"; MessagesFile: "compiler:Default.isl,{#ChineseIsl}"

[CustomMessages]
chs.DesktopIcon=在桌面创建快捷方式
chs.LaunchApp=打开 YCBox
chs.DeleteData=要不要同时删除 YCBox 的数据？%n%n· Data：设置、流氓软件和右键菜单的备份、卸载残留备份、日志%n· Tools：在常用工具页下载的工具%n%n删除后，之前的修改就没法用 YCBox 恢复了。选“否”会保留它们，以后重新安装 YCBox 还能接着用。

[Tasks]
Name: "desktopicon"; Description: "{cm:DesktopIcon}"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Excludes: "*.pdb,\Data\*,\Tools\*,\_update\*"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\YCBox"; Filename: "{app}\YCBox.exe"
Name: "{autodesktop}\YCBox"; Filename: "{app}\YCBox.exe"; Tasks: desktopicon

[Run]
; YCBox 要管理员权限，用 shellexec 让 Windows 按程序清单处理
Filename: "{app}\YCBox.exe"; Description: "{cm:LaunchApp}"; Flags: nowait postinstall skipifsilent shellexec

[Code]
function IsKept(const Name: String; KeepData: Boolean): Boolean;
begin
  { 卸载程序自己（unins000.exe/.dat）由 Inno Setup 最后删除 }
  Result := (CompareText(Copy(Name, 1, 5), 'unins') = 0) or
            (KeepData and ((CompareText(Name, 'Data') = 0) or (CompareText(Name, 'Tools') = 0)));
end;

{ 卸载完再清一遍程序文件夹：以后在线更新带进来的文件不在安装记录里，卸载程序不认识它们。 }
procedure CleanAppDir(KeepData: Boolean);
var
  Dir: String;
  Find: TFindRec;
begin
  Dir := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  { 只清名字里带 YCBox 的文件夹：用户把程序装在 D:\ 或别的共用文件夹时，不能把别人的文件一起删掉 }
  if (Pos('YCBOX', Uppercase(ExtractFileName(Dir))) = 0) or (Length(Dir) <= 3) then
    Exit;
  if FindFirst(Dir + '\*', Find) then
  begin
    try
      repeat
        if (Find.Name <> '.') and (Find.Name <> '..') and not IsKept(Find.Name, KeepData) then
        begin
          if Find.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then
            DelTree(Dir + '\' + Find.Name, True, True, True)
          else
            DeleteFile(Dir + '\' + Find.Name);
        end;
      until not FindNext(Find);
    finally
      FindClose(Find);
    end;
  end;
  RemoveDir(Dir);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  KeepData: Boolean;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    KeepData := True;
    if not UninstallSilent then
      KeepData := MsgBox(CustomMessage('DeleteData'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2) <> IDYES;
    CleanAppDir(KeepData);
  end;
end;
