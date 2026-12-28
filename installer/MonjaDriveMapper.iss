#ifndef PublishDir
  #define PublishDir "..\dist\MonjaDriveMapper-1.3.3-x64"
#endif
#ifndef WinFspMsi
  #define WinFspMsi "..\.tools\winfsp\winfsp.msi"
#endif
[Setup]
AppId={{4C0A00D2-D938-46B2-B49A-B60BDD7ED815}
AppName=Monja Drive Mapper
AppVersion=1.3.3
UninstallDisplayName=Monja Drive Mapper
AppPublisher=Monja Drive Mapper contributors
DefaultDirName={autopf}\Monja Drive Mapper
DefaultGroupName=Monja Drive Mapper
DisableDirPage=no
OutputDir=..\dist
OutputBaseFilename=MonjaDriveMapper-Setup-1.3.3-x64
UninstallDisplayIcon={app}\MonjaDriveMapper.exe
SetupIconFile=..\src\Assets\monja.ico
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.22000
PrivilegesRequired=admin
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=force
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "japanese"; MessagesFile: "compiler:Languages\Japanese.isl"
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
english.WinFspOld=A newer WinFsp is installed. Use a Monja installer with an equal or newer WinFsp.
japanese.WinFspOld=同梱版より新しい WinFsp が入っています。同等以上の WinFsp を同梱したセットアップを使用してください。
chinesesimp.WinFspOld=已安装比内置版本更新的 WinFsp。请使用包含同等或更新版本的安装程序。
english.RemoveError=Could not remove %1. Exit code: %2.
japanese.RemoveError=%1 を削除できませんでした。終了コードは %2 です。
chinesesimp.RemoveError=无法卸载 %1。退出代码：%2。
english.RemoveRestart=Restart Windows to complete the old WinFsp removal, then run this setup again.
japanese.RemoveRestart=旧 WinFsp の削除を完了するため Windows を再起動し、このセットアップを再実行してください。
chinesesimp.RemoveRestart=请重启 Windows 完成旧版 WinFsp 的卸载，然后重新运行安装程序。
english.WinFspError=WinFsp setup did not complete. Windows Installer exit code: %1.
japanese.WinFspError=WinFsp のインストールが完了しませんでした。Windows Installer 終了コードは %1 です。
chinesesimp.WinFspError=WinFsp 安装未完成。Windows Installer 退出代码为 %1。
english.StopError=Could not stop the installed Monja Drive Mapper processes.
japanese.StopError=インストール済みの Monja Drive Mapper プロセスを停止できませんでした。
chinesesimp.StopError=无法停止已安装的 Monja Drive Mapper 进程。
english.StartupStateError=Could not preserve the Windows sign-in startup setting. Setup cannot continue.
japanese.StartupStateError=Windows ログオン時の自動起動設定を引き継げませんでした。セットアップを続行できません。
chinesesimp.StartupStateError=无法保留 Windows 登录时启动设置，安装程序无法继续。
english.CloseMonja=Setup will force-close Monja and its rclone processes, uninstall the existing Monja and WinFsp, and install the bundled versions. Open writes and applications using WinFsp may be interrupted. Continue?
japanese.CloseMonja=Monja とその rclone を強制終了し、既存の Monja と WinFsp を削除して同梱版をインストールします。ファイルの書き込みや WinFsp を使用する他のアプリに影響することがあります。続行しますか？
chinesesimp.CloseMonja=安装程序将强制关闭 Monja 及其 rclone，卸载现有 Monja 和 WinFsp，并安装内置版本。写入操作和使用 WinFsp 的其他应用可能中断。是否继续？

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Excludes: "winfsp\winfsp.msi"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#WinFspMsi}"; DestName: "winfsp.msi"; Flags: dontcopy
Source: "Startup.ps1"; Flags: dontcopy

[Dirs]
Name: "{app}\log"; Permissions: users-modify; Flags: uninsneveruninstall

[Icons]
Name: "{group}\Monja Drive Mapper"; Filename: "{app}\MonjaDriveMapper.exe"
Name: "{autodesktop}\Monja Drive Mapper"; Filename: "{app}\MonjaDriveMapper.exe"; Tasks: desktopicon

[Code]
const
  MonjaUninstallKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{4C0A00D2-D938-46B2-B49A-B60BDD7ED815}_is1';
  WinFspUpgradeCode = '{5466A3D8-3AA1-4240-B6A0-3A051940A3EC}';
  LegacyWinFspUpgradeCode = '{82F812D9-4083-4EF1-8BC8-0F1EDA05B46B}';
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

var
  WinFspRestart: Boolean;
  StartupCaptured: Boolean;

function MonjaStartupMatches(Startup, Directory: String): Boolean;
var
  Command: String;
begin
  Command := '"' + AddBackslash(Directory) + 'MonjaDriveMapper.exe"';
  Result := (CompareText(Startup, Command) = 0) or (CompareText(Startup, Command + ' --logon') = 0);
end;

function MsiEnumRelatedProducts(UpgradeCode: String; Reserved, Index: Cardinal;
  ProductCode: String): Cardinal;
  external 'MsiEnumRelatedProductsW@{sys}\msi.dll stdcall setuponly';

function WinFspVersion(var Version: Int64): Boolean;
var
  Path: String;
begin
  Result := RegQueryStringValue(HKLM32, 'SOFTWARE\WinFsp', 'InstallDir', Path) and
    GetPackedVersion(AddBackslash(Path) + 'bin\winfsp-x64.dll', Version);
  if not Result then
    Result := RegQueryStringValue(HKLM64, 'SOFTWARE\WinFsp', 'InstallDir', Path) and
      GetPackedVersion(AddBackslash(Path) + 'bin\winfsp-x64.dll', Version);
end;

function MonjaProcesses(Directory: String; Stop: Boolean): Integer; forward;

function RunStartupScript(Action: String; Existing: Boolean): Integer;
var
  ExitCode: Integer;
  ExistingArg, Command: String;
begin
  ExistingArg := 'false';
  if Existing then ExistingArg := 'true';
  Command := '-NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{tmp}\Startup.ps1') + '" -Action ' + Action + ' -AppPath "' +
    ExpandConstant('{app}\MonjaDriveMapper.exe') + '" -ExistingInstall ' + ExistingArg;
  Result := -1;
  if ExecAsOriginalUser(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    Command, '', SW_HIDE, ewWaitUntilTerminated, ExitCode) then Result := ExitCode;
end;

function WinFspProduct(var Code: String): Integer;
begin
  SetLength(Code, 39);
  Result := MsiEnumRelatedProducts(WinFspUpgradeCode, 0, 0, Code);
  if Result = 259 then Result := MsiEnumRelatedProducts(LegacyWinFspUpgradeCode, 0, 0, Code);
  if Result = 0 then SetLength(Code, 38) else Code := '';
end;

function RunMsi(Arguments: String): Integer;
var
  ExitCode: Integer;
begin
  Result := -1;
  if Exec(ExpandConstant('{sys}\msiexec.exe'), Arguments + ' /qn /norestart', '',
    SW_HIDE, ewWaitUntilTerminated, ExitCode) then Result := ExitCode;
end;

function PreviousMonja(var Directory, Uninstaller: String): Boolean;
var
  Root: Integer;
  Command: String;
  Delimiter: Integer;
begin
  Root := HKLM64;
  if not RegKeyExists(Root, MonjaUninstallKey) then Root := HKLM32;
  Result := RegKeyExists(Root, MonjaUninstallKey);
  if not Result then Exit;
  if not RegQueryStringValue(Root, MonjaUninstallKey, 'InstallLocation', Directory) then Directory := '';
  if not RegQueryStringValue(Root, MonjaUninstallKey, 'UninstallString', Command) then Exit;
  if Copy(Command, 1, 1) = '"' then begin
    Delete(Command, 1, 1);
    Delimiter := Pos('"', Command);
    if Delimiter > 0 then Uninstaller := Copy(Command, 1, Delimiter - 1);
  end else Uninstaller := Command;
  if (Directory = '') or (CompareText(AddBackslash(ExtractFileDir(Uninstaller)), AddBackslash(Directory)) <> 0)
    or (CompareText(Copy(ExtractFileName(Uninstaller), 1, 5), 'unins') <> 0)
    or (CompareText(ExtractFileExt(Uninstaller), '.exe') <> 0) or not FileExists(Uninstaller) then Uninstaller := '';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Version: Int64;
  ExitCode, ProductStatus, Running, TargetRunning: Integer;
  ProductCode, OldDirectory, Uninstaller, Ignored: String;
  HasMonja, HasWinFsp: Boolean;
begin
  Result := '';
  HasMonja := PreviousMonja(OldDirectory, Uninstaller);
  if HasMonja and (Uninstaller = '') then begin
    Result := FmtMessage(CustomMessage('RemoveError'), ['Monja Drive Mapper', '-1']); Exit;
  end;
  ProductStatus := WinFspProduct(ProductCode);
  HasWinFsp := ProductStatus = 0;
  if not HasWinFsp and ((ProductStatus <> 259) or WinFspVersion(Version)) then begin
    Result := FmtMessage(CustomMessage('RemoveError'), ['WinFsp', IntToStr(ProductStatus)]); Exit;
  end;
  if HasWinFsp and WinFspVersion(Version) and
    (ComparePackedVersion(Version, PackVersionComponents(2, 2, 26323, 0)) > 0) then begin
    Result := CustomMessage('WinFspOld'); Exit;
  end;
  Running := 0;
  if HasMonja then Running := MonjaProcesses(OldDirectory, False);
  TargetRunning := MonjaProcesses(ExpandConstant('{app}'), False);
  if ((Running <> 0) and (Running <> 2)) or ((TargetRunning <> 0) and (TargetRunning <> 2)) then begin
    Result := CustomMessage('StopError'); Exit;
  end;
  if (HasMonja or HasWinFsp or (TargetRunning = 2)) and not WizardSilent then
    if SuppressibleMsgBox(CustomMessage('CloseMonja'), mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) <> IDYES then begin
      Result := CustomMessage('CloseMonja'); Exit;
    end;

  ExtractTemporaryFile('winfsp.msi');
  if not StartupCaptured then begin
    ExtractTemporaryFile('Startup.ps1');
    if RunStartupScript('capture', HasMonja) <> 0 then begin
      Result := CustomMessage('StartupStateError'); Exit;
    end;
    StartupCaptured := True;
  end;
  if HasMonja and (MonjaProcesses(OldDirectory, True) <> 0) then begin
    Result := CustomMessage('StopError'); Exit;
  end;
  if MonjaProcesses(ExpandConstant('{app}'), True) <> 0 then begin
    Result := CustomMessage('StopError'); Exit;
  end;
  if HasMonja then begin
    ExitCode := -1;
    if not Exec(Uninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', OldDirectory, SW_HIDE,
      ewWaitUntilTerminated, ExitCode) or (ExitCode <> 0) or PreviousMonja(Ignored, Uninstaller) then begin
      Result := FmtMessage(CustomMessage('RemoveError'), ['Monja Drive Mapper', IntToStr(ExitCode)]); Exit;
    end;
  end;
  while ProductStatus = 0 do begin
    ExitCode := RunMsi('/x ' + ProductCode);
    if (ExitCode = 3010) or (ExitCode = 1641) then begin
      NeedsRestart := True; Result := CustomMessage('RemoveRestart'); Exit;
    end;
    if ExitCode <> 0 then begin
      Result := FmtMessage(CustomMessage('RemoveError'), ['WinFsp', IntToStr(ExitCode)]); Exit;
    end;
    Ignored := ProductCode;
    ProductStatus := WinFspProduct(ProductCode);
    if CompareText(Ignored, ProductCode) = 0 then begin
      Result := FmtMessage(CustomMessage('RemoveError'), ['WinFsp', '0']); Exit;
    end;
  end;
  if (ProductStatus <> 259) or WinFspVersion(Version) then begin
    Result := FmtMessage(CustomMessage('RemoveError'), ['WinFsp', IntToStr(ProductStatus)]); Exit;
  end;
  ExitCode := RunMsi('/i "' + ExpandConstant('{tmp}\winfsp.msi') + '"');
  if (ExitCode = 3010) or (ExitCode = 1641) then begin WinFspRestart := True; Exit; end;
  if (ExitCode = 0) and WinFspVersion(Version) and
    (ComparePackedVersion(Version, PackVersionComponents(2, 2, 26323, 0)) = 0) then Exit;
  Result := FmtMessage(CustomMessage('WinFspError'), [IntToStr(ExitCode)]);
end;

function NeedRestart(): Boolean;
begin
  Result := WinFspRestart;
end;

function MonjaProcesses(Directory: String; Stop: Boolean): Integer;
var
  ExitCode: Integer;
  Command: String;
begin
  Result := 0;
  if not DirExists(Directory) then Exit;
  if Stop then Command := '$stop=$true; ' else Command := '$stop=$false; ';
  Command := Command + '$ErrorActionPreference=''Stop''; try { ' +
    'if (![Environment]::Is64BitProcess) { exit 1 }; ' +
    'foreach ($relative in ''MonjaDriveMapper.exe'', ''rclone\rclone.exe'') { ' +
    '$target=[IO.Path]::GetFullPath((Join-Path (Get-Location).Path $relative)); ' +
    '$name=[IO.Path]::GetFileNameWithoutExtension($target); ' +
    'foreach ($p in Get-Process -Name $name -ErrorAction SilentlyContinue) { ' +
    'if ($p.HasExited) { continue }; $path=$p.Path; ' +
    'if (!$path) { if (!$p.HasExited) { exit 1 }; continue }; ' +
    'if ([IO.Path]::GetFullPath($path) -eq $target) { ' +
    'if (!$stop) { exit 2 }; ' +
    'try { $p.Kill(); if (!$p.WaitForExit(10000)) { exit 1 } } ' +
    'catch { if (!$p.HasExited) { throw } } } } }; exit 0 } catch { exit 1 }';
  Result := 1;
  if ExecWithNativeSysDir(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -Command "' + Command + '"',
    Directory, SW_HIDE, ewWaitUntilTerminated, ExitCode) then Result := ExitCode;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Directory: String;
begin
  if CurStep = ssPostInstall then begin
    if RunStartupScript('restore', False) <> 0 then
      RaiseException(CustomMessage('StartupStateError'));
    Exit;
  end;
  if CurStep <> ssInstall then Exit;
  Directory := ExpandConstant('{app}');
  if (MonjaProcesses(Directory, True) <> 0) or (MonjaProcesses(Directory, False) <> 0) then
    RaiseException(CustomMessage('StopError'));
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Startup: String;
begin
  if (CurUninstallStep = usUninstall) and (MonjaProcesses(ExpandConstant('{app}'), True) <> 0) then begin
    if not UninstallSilent then MsgBox(CustomMessage('StopError'), mbError, MB_OK);
    Abort;
  end;
  if (CurUninstallStep = usPostUninstall) and
    RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'MonjaDriveMapper', Startup) and
    MonjaStartupMatches(Startup, ExpandConstant('{app}')) then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'MonjaDriveMapper');
end;
