#define MyAppName "RDP 管理器"
#define MyAppVersion "1.2.0"
#define MyAppPublisher "RemoteDesktopManager"
#define MyAppExeName "RemoteDesktopManager.exe"

[Setup]
AppId={{1F9F06F9-E0C0-45EF-B95A-F62A386AA1CB}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={code:GetInstallDirectory}
DefaultGroupName={#MyAppName}
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
UsePreviousAppDir=yes
CloseApplications=yes
CloseApplicationsFilter={#MyAppExeName}
RestartApplications=no
SetupMutex=RemoteDesktopManager.Setup
SetupIconFile=..\src\RemoteDesktopManager.App\Assets\app-icon-v1.ico
DisableWelcomePage=no
OutputDir=Output
OutputBaseFilename=RDP-Manager-Setup-{#MyAppVersion}-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\{#MyAppExeName}
SetupLogging=yes
VersionInfoVersion={#MyAppVersion}

[Languages]
Name: "chinesesimp"; MessagesFile: "ChineseSimplified.isl"

[Files]
Source: "..\artifacts\publish\win-x64\*"; DestDir: "{app}"; Excludes: "RDPManagerPreview.exe,RDPThemePreview.exe,RDPDialogPreview.exe"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{userdesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "启动 {#MyAppName}"; Flags: nowait postinstall skipifsilent

[Registry]
Root: HKCU; Subkey: "Software\RemoteDesktopManager"; ValueType: string; ValueName: "InstallLocation"; ValueData: "{app}"; Flags: uninsdeletevalue
Root: HKCU; Subkey: "Software\RemoteDesktopManager"; ValueType: string; ValueName: "Version"; ValueData: "{#MyAppVersion}"; Flags: uninsdeletevalue uninsdeletekeyifempty

[Code]
var
  InstalledVersion: string;
  InstalledLocation: string;
  RecordedVersion: string;
  RecordedLocation: string;
  PreviousInstallationDetected: Boolean;
  InstallationRecordFound: Boolean;
  ManualDirectorySelection: Boolean;

function ValidateInstallationPath(Candidate: string; FallbackVersion: string): Boolean;
var
  CandidateExecutable: string;
  FileVersion: string;
begin
  Result := False;
  Candidate := RemoveBackslashUnlessRoot(RemoveQuotes(Trim(Candidate)));
  if Candidate = '' then
    Exit;

  CandidateExecutable := AddBackslash(Candidate) + '{#MyAppExeName}';
  if not FileExists(CandidateExecutable) then
  begin
    Log('忽略不含主程序的陈旧安装目录：' + Candidate);
    Exit;
  end;

  InstalledLocation := Candidate;
  if GetVersionNumbersString(CandidateExecutable, FileVersion) then
    InstalledVersion := FileVersion
  else if FallbackVersion <> '' then
    InstalledVersion := FallbackVersion
  else
    InstalledVersion := '未知';
  Result := True;
end;

function TryReadManagedLocation(): Boolean;
var
  Candidate: string;
  Version: string;
begin
  Result := False;
  if RegQueryStringValue(HKCU, 'Software\RemoteDesktopManager', 'InstallLocation', Candidate) then
  begin
    RegQueryStringValue(HKCU, 'Software\RemoteDesktopManager', 'Version', Version);
    Result := ValidateInstallationPath(Candidate, Version);
    if Result then
      Log('使用应用最近运行时记录的安装目录：' + InstalledLocation);
  end;
end;

function TryReadInstallation(RootKey: Integer): Boolean;
var
  UninstallKey: string;
  Candidate: string;
  DisplayIcon: string;
  CommaPosition: Integer;
begin
  Result := False;
  UninstallKey := 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{1F9F06F9-E0C0-45EF-B95A-F62A386AA1CB}_is1';
  if not RegQueryStringValue(RootKey, UninstallKey, 'DisplayVersion', RecordedVersion) then
    Exit;

  InstallationRecordFound := True;

  if RegQueryStringValue(RootKey, UninstallKey, 'Inno Setup: App Path', Candidate) then
  begin
    if RecordedLocation = '' then RecordedLocation := Candidate;
    if ValidateInstallationPath(Candidate, RecordedVersion) then begin Result := True; Exit; end;
  end;

  if RegQueryStringValue(RootKey, UninstallKey, 'InstallLocation', Candidate) then
  begin
    if RecordedLocation = '' then RecordedLocation := Candidate;
    if ValidateInstallationPath(Candidate, RecordedVersion) then begin Result := True; Exit; end;
  end;

  if RegQueryStringValue(RootKey, UninstallKey, 'DisplayIcon', DisplayIcon) then
  begin
    CommaPosition := Pos(',', DisplayIcon);
    if CommaPosition > 0 then DisplayIcon := Copy(DisplayIcon, 1, CommaPosition - 1);
    Candidate := ExtractFileDir(RemoveQuotes(DisplayIcon));
    if ValidateInstallationPath(Candidate, RecordedVersion) then begin Result := True; Exit; end;
  end;
end;

function DetectPreviousInstallation(): Boolean;
var
  DefaultLocation: string;
begin
  InstalledVersion := '';
  InstalledLocation := '';
  RecordedVersion := '';
  RecordedLocation := '';
  InstallationRecordFound := False;
  ManualDirectorySelection := False;

  Result := TryReadManagedLocation();
  if not Result then Result := TryReadInstallation(HKCU);
  if not Result and IsWin64 then Result := TryReadInstallation(HKLM64);
  if not Result then Result := TryReadInstallation(HKLM32);

  { 兼容卸载项丢失但程序文件仍然存在的旧安装。 }
  if not Result then
  begin
    DefaultLocation := ExpandConstant('{localappdata}\Programs\RemoteDesktopManager');
    Result := ValidateInstallationPath(DefaultLocation, '');
  end;

  if Result then
    Log(Format('检测到已安装版本 %s，安装目录：%s', [InstalledVersion, InstalledLocation]))
  else
    Log('未检测到旧版本，将执行全新安装。');
end;

function GetInstallDirectory(Param: string): string;
begin
  if PreviousInstallationDetected and not ManualDirectorySelection and (InstalledLocation <> '') then
    Result := RemoveBackslashUnlessRoot(InstalledLocation)
  else if ManualDirectorySelection and (RecordedLocation <> '') then
    Result := RemoveBackslashUnlessRoot(RecordedLocation)
  else
    Result := ExpandConstant('{localappdata}\Programs\RemoteDesktopManager');
end;

function InitializeSetup(): Boolean;
var
  PromptText: string;
  PromptResult: Integer;
begin
  PreviousInstallationDetected := DetectPreviousInstallation();
  Result := True;

  if PreviousInstallationDetected and not WizardSilent() then
  begin
    PromptText := '检测到已安装的 RDP 管理器。' + #13#10 + #13#10 +
      '当前版本：' + InstalledVersion + #13#10 +
      '新版本：{#MyAppVersion}' + #13#10 + #13#10 +
      '原安装目录：' + GetInstallDirectory('') + #13#10 + #13#10 +
      '安装程序将关闭正在运行的旧版本，并直接覆盖更新。' + #13#10 +
      '已有连接配置和 Windows 凭据会完整保留。' + #13#10 + #13#10 +
      '选择“是”使用该目录覆盖升级；选择“否”手动选择正确的旧目录。';
    PromptResult := MsgBox(PromptText, mbConfirmation, MB_YESNOCANCEL);
    if PromptResult = IDYES then
      Result := True
    else if PromptResult = IDNO then
    begin
      ManualDirectorySelection := True;
      Result := True;
    end
    else
      Result := False;
  end
  else if InstallationRecordFound and not PreviousInstallationDetected then
  begin
    if WizardSilent() then
    begin
      Log('旧安装记录中的目录均无有效主程序；静默升级已安全终止。');
      Result := False;
    end
    else
    begin
      ManualDirectorySelection := True;
      Result := MsgBox('检测到旧版本安装记录，但记录的目录中没有找到 {#MyAppExeName}。' + #13#10 + #13#10 +
        '请在下一步手动选择实际的旧版本安装目录。', mbError, MB_OKCANCEL) = IDOK;
    end;
  end;
end;

procedure InitializeWizard();
begin
  if PreviousInstallationDetected and not ManualDirectorySelection then
  begin
    { 强制升级沿用扫描到的旧目录，不再依赖 Inno 的历史目录推断。 }
    WizardForm.DirEdit.Text := GetInstallDirectory('');
    WizardForm.WelcomeLabel2.Caption := Format('检测到已安装版本 %s。安装程序将关闭正在运行的 RDP 管理器，并直接覆盖升级到 %s。' + #13#10 + #13#10 + '已有连接配置和 Windows 凭据会完整保留。', [InstalledVersion, '{#MyAppVersion}']);
  end;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  { 覆盖升级不允许误改安装目录；全新安装仍可自行选择。 }
  Result := PreviousInstallationDetected and not ManualDirectorySelection and (PageID = wpSelectDir);
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = wpSelectDir) and ManualDirectorySelection then
  begin
    if not ValidateInstallationPath(WizardDirValue(), RecordedVersion) then
    begin
      MsgBox('所选目录中没有找到 {#MyAppExeName}。请选择实际的旧版本安装目录。', mbError, MB_OK);
      Result := False;
    end
    else
    begin
      PreviousInstallationDetected := True;
      Log('用户手动确认旧版本安装目录：' + InstalledLocation);
    end;
  end;
end;
