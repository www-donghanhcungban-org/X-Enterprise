; X-MCP: một bản cài cho Windows — add-in AutoCAD 2026 + hub (Python nhúng) chạy nền + ứng dụng desktop, không cần quyền quản trị.
; Dựng bằng scripts\build-installer.py (chuẩn bị thư mục Stage rồi gọi iscc). Tham số dòng lệnh khi cài:
;   /SKIPSYSTEM=1  chỉ chép file vào thư mục cài (không đụng ApplicationPlugins, không đăng ký tác vụ) — dùng để thử.
#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SetupBase
  #define SetupBase "XMCP-Setup-" + AppVersion
#endif
#ifndef Stage
  #error "Thiếu /DStage=<thư mục chuẩn bị>"
#endif

[Setup]
AppId={{6F1D0C52-8A47-4E39-B2C6-5D9E3A71F0B9}
AppName=X-Enterprise
SetupMutex=XEnterprise.Setup.6F1D0C52
AppVersion={#AppVersion}
AppPublisher=X-Enterprise
DefaultDirName={localappdata}\XMCP
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
OutputBaseFilename={#SetupBase}
OutputDir={#Stage}\..
UninstallFilesDir={app}\uninstall
; Do not inherit the legacy recursive deletion of the user's data directory.
UninstallLogMode=overwrite
Uninstallable=TouchSystem
CreateUninstallRegKey=TouchSystem
CloseApplications=no
; Gói Python cũ bị xoá trước khi chép. Huỷ giữa chừng thì hub mất gói, nên không cho huỷ lúc đang chép.
AllowCancelDuringInstall=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
#ifdef WithRevit
Source: "{#Stage}\revit\XMEP\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2024\XMEP"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: TouchSystem
Source: "{#Stage}\revit\XMEP.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2024"; Flags: ignoreversion; Check: TouchSystem
Source: "{#Stage}\revit\XMEP.Publish.addin"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2024"; Flags: ignoreversion; Check: TouchSystem
Source: "{#Stage}\revit\XMEP.addin"; DestDir: "{app}\revit-ownership"; Flags: ignoreversion; Check: TouchSystem
Source: "{#Stage}\revit\XMEP.Publish.addin"; DestDir: "{app}\revit-ownership"; Flags: ignoreversion; Check: TouchSystem
#endif
Source: "{#Stage}\desktop\*"; DestDir: "{app}\desktop"; Flags: ignoreversion
; Tệp nhỏ mở trang X-Launch của ứng dụng, vì lối tắt đã tạo và đã ghim còn trỏ tới đây.
Source: "{#Stage}\launcher\*"; DestDir: "{app}\launcher"; Flags: ignoreversion
Source: "{#Stage}\python\*"; DestDir: "{app}\python"; Flags: recursesubdirs createallsubdirs ignoreversion
Source: "{#Stage}\chay_hub.pyw"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Stage}\dang-ky-tac-vu.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Stage}\addin\XmcpBridge.bundle\*"; DestDir: "{userappdata}\Autodesk\ApplicationPlugins\XmcpBridge.bundle"; Flags: recursesubdirs createallsubdirs ignoreversion; Check: TouchSystem

; Lối tắt dự án cũ trỏ vào tên tệp trước khi đổi tên ứng dụng.
Source: "{#Stage}\launcher\X-Launch.exe"; DestDir: "{app}\desktop"; DestName: "X-Explorer.exe"; Flags: ignoreversion; Check: UpgradingXmcp

[InstallDelete]
; Chép đè không xoá gói của bản trước. Chỉ xoá thư mục gói, bộ cài chép lại đầy đủ ngay sau đó.
Type: filesandordirs; Name: "{app}\python\Lib\site-packages"; Check: UpgradingXmcp
; Giao diện của bản X-Launch riêng ở các bộ cài trước.
Type: files; Name: "{app}\launcher\ui\*"
Type: dirifempty; Name: "{app}\launcher\ui"
Type: files; Name: "{userprograms}\X-MCP AI-Launch.lnk"; Check: TouchSystem

Type: files; Name: "{userprograms}\X-Enterprise Explorer.lnk"; Check: TouchSystem

[Icons]
Name: "{userprograms}\X-Enterprise"; Filename: "{app}\desktop\X-Enterprise.exe"; WorkingDir: "{app}\desktop"; Check: TouchSystem
Name: "{userprograms}\X-Launch"; Filename: "{app}\desktop\X-Enterprise.exe"; Parameters: "--page launch"; WorkingDir: "{app}\desktop"; Check: TouchSystem

Name: "{userprograms}\X-Enterprise - Tệp"; Filename: "{app}\desktop\X-Enterprise.exe"; Parameters: "--module files"; WorkingDir: "{app}\desktop"; Check: TouchSystem
Name: "{userprograms}\X-Enterprise - Trò chuyện"; Filename: "{app}\desktop\X-Enterprise.exe"; Parameters: "--module chat"; WorkingDir: "{app}\desktop"; Check: TouchSystem
Name: "{userprograms}\X-Enterprise - Studio"; Filename: "{app}\desktop\X-Enterprise.exe"; Parameters: "--module studio"; WorkingDir: "{app}\desktop"; Check: TouchSystem
Name: "{userprograms}\X-Enterprise - X-Launch"; Filename: "{app}\desktop\X-Enterprise.exe"; Parameters: "--module launch"; WorkingDir: "{app}\desktop"; Check: TouchSystem

[Run]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File ""{app}\dang-ky-tac-vu.ps1"" -App ""{app}"""; Flags: runhidden waituntilterminated; Check: TouchSystem; StatusMsg: "Đăng ký hub chạy nền..."

[UninstallRun]
Filename: "schtasks.exe"; Parameters: "/End /TN XMCP-Hub"; Flags: runhidden waituntilterminated; RunOnceId: "EndHub"
Filename: "schtasks.exe"; Parameters: "/Delete /TN XMCP-Hub /F"; Flags: runhidden waituntilterminated; RunOnceId: "DelHub"

[Code]
var
  HubDisabled: Boolean;

function TouchSystem: Boolean;
begin
  Result := ExpandConstant('{param:SKIPSYSTEM|0}') <> '1';
end;

// Chỉ đúng khi thư mục cài đã có bản X-MCP: ai chọn nhầm thư mục đang chứa Python khác thì không mất gì.
function UpgradingXmcp: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\chay_hub.pyw'));
end;

function Running(Name: String): Boolean;
var
  Code: Integer;
begin
  // tasklist trả 0 và in tên tiến trình nếu thấy; dùng find để ra mã thoát 0/1.
  Result := Exec(ExpandConstant('{sys}\cmd.exe'), '/C tasklist /FI "IMAGENAME eq ' + Name + '" | find /I "' + Name + '"',
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

#ifdef WithRevit
function OwnedManifest(Folder, Name: String): Boolean;
var
  Saved, Target: String;
begin
  Result := False;
  Saved := ExpandConstant('{app}\revit-ownership\') + Name;
  Target := Folder + Name;
  if not FileExists(Saved) or not FileExists(Target) then exit;
  Result := GetSHA256OfFile(Saved) = GetSHA256OfFile(Target);
end;

function CheckRevit: String;
var
  Folder: String;
begin
  Result := 'Hãy đóng Revit trước khi cài add-in, rồi chạy lại bộ cài.';
  if Running('Revit.exe') then exit;
  Folder := ExpandConstant('{userappdata}\Autodesk\Revit\Addins\2024\');
  Result := 'Không xác nhận được bộ X-MEP hiện có. Hãy kiểm tra và sao lưu trước khi cài. ' + Folder;
  if FileExists(Folder + 'XMEP') or DirExists(Folder + 'XMEP.addin') or
     DirExists(Folder + 'XMEP.Publish.addin') then exit;
  if DirExists(Folder + 'XMEP') or FileExists(Folder + 'XMEP.addin') or
     FileExists(Folder + 'XMEP.Publish.addin') then
  begin
    if not (UpgradingXmcp and OwnedManifest(Folder, 'XMEP.addin') and
            OwnedManifest(Folder, 'XMEP.Publish.addin')) then exit;
  end;
  Result := '';
end;
#endif

// Tiến trình khác còn dùng Python đã cài (ví dụ `xmcp stdio`) thì xoá gói được mà chép đè thì không.
// Hub do chính bộ cài tắt ở bước sau, nên chỉ được bỏ qua khi bộ cài thật sự tắt nó.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Folder, Query: String;
  Code: Integer;
begin
  Result := '';
#ifdef WithRevit
  if TouchSystem then Result := CheckRevit;
  if Result <> '' then exit;
#endif
  if not UpgradingXmcp then exit;
  Folder := ExpandConstant('{app}\python\');
  StringChangeEx(Folder, '''', '''''', True);
  Query := '$f = ''' + Folder + '''; $busy = Get-CimInstance Win32_Process -ErrorAction Stop | Where-Object {' +
    ' $_.ExecutablePath -and $_.ExecutablePath.StartsWith($f, [StringComparison]::OrdinalIgnoreCase) }';
  if TouchSystem and (ExpandConstant('{param:WAITFOREXIT|0}') = '1') then
    Query := Query + '; if (-not (Get-ScheduledTask -TaskName XMCP-Hub -ErrorAction Stop).Settings.Enabled) { exit 2 }; ' +
      '$connections = Get-NetTCPConnection -ErrorAction Stop | Where-Object {' +
      ' $_.State -eq ''Established'' -and $busy.ProcessId -contains $_.OwningProcess }; ' +
      'if ($connections) { exit 2 }; $busy = $busy';
  if TouchSystem then
    Query := Query + ' | Where-Object { $_.CommandLine -notmatch ''chay_hub\.pyw|-m xmcp serve'' }';
  Query := Query + '; if ($busy) { exit 1 }';
  if not Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'), '-NoProfile -Command "' + Query + '"',
    '', SW_HIDE, ewWaitUntilTerminated, Code) or (Code <> 0) then
  begin
    Result := 'Còn chương trình đang dùng Python của X-MCP, hoặc không kiểm tra được. ' +
      'Hãy đóng các công cụ AI đang nối X-MCP rồi chạy lại bộ cài.';
    if Code = 2 then
      Result := 'Đã hoãn cập nhật. Hub đang có kết nối hoặc tác vụ XMCP-Hub đang tắt.';
  end;
end;

function HubEnabled: Boolean;
var
  Code: Integer;
begin
  // Mã 0 chỉ khi tác vụ có thật và đang bật. Đọc cờ bật, không đọc State: tác vụ đã tắt mà hub còn chạy thì State vẫn là Running.
  Result := Exec('powershell.exe', '-NoProfile -ExecutionPolicy Bypass -Command "if (-not (Get-ScheduledTask -TaskName XMCP-Hub -ErrorAction Stop).Settings.Enabled) { exit 1 }"',
    '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
end;

function InitializeSetup: Boolean;
var
  WaitCount: Integer;
begin
  Result := True;
  if TouchSystem and (ExpandConstant('{param:WAITFOREXIT|0}') = '1') then
    for WaitCount := 1 to 20 do
    begin
      if not (Running('X-Enterprise.exe') or Running('X-Explorer.exe')) then break;
      Sleep(500);
    end;
  if TouchSystem and Running('acad.exe') then
  begin
    MsgBox('Hãy đóng AutoCAD trước khi cài add-in, rồi chạy lại bộ cài.', mbError, MB_OK);
    Result := False;
  end
  else if TouchSystem and (Running('X-Enterprise.exe') or Running('X-Explorer.exe')) then
  begin
    MsgBox('Hãy đóng cửa sổ X-Enterprise rồi chạy lại bộ cài.', mbError, MB_OK);
    Result := False;
  end
  else if TouchSystem and (Running('X-Launch.exe') or Running('AI-Launch.exe')) then
  begin
    MsgBox('Hãy bấm Thoát ở góc dưới bên trái cửa sổ X-Launch rồi chạy lại bộ cài.', mbError, MB_OK);
    Result := False;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
  WasEnabled: Boolean;
#ifdef WithRevit
  RevitError: String;
#endif
begin
  // Dừng hub cũ trước khi chép file (python.exe đang chạy sẽ khoá file).
  if (CurStep = ssInstall) and TouchSystem then
  begin
    // Chủ máy có thể đã tự tắt tác vụ để lùi kho. Khi đó huỷ cài không được bật lại.
    WasEnabled := HubEnabled;
    // Tắt tác vụ trước, nếu không lịch lặp 5 phút bật lại hub giữa lúc đang chép.
    HubDisabled := Exec('schtasks.exe', '/Change /TN XMCP-Hub /DISABLE', '', SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0) and WasEnabled;
    Exec('schtasks.exe', '/End /TN XMCP-Hub', '', SW_HIDE, ewWaitUntilTerminated, Code);
    // Tiến trình hub cần vài giây mới nhả tệp. Xoá gói ngay thì còn tệp bị khoá ở lại.
    Sleep(3000);
#ifdef WithRevit
    // Kiểm lại sau khi chờ hub nhả tệp, ngay trước bước chép.
    RevitError := CheckRevit;
    if RevitError <> '' then RaiseException(RevitError);
#endif
  end;
end;

procedure DeinitializeSetup;
var
  Code: Integer;
begin
  // Cài xong thì dang-ky-tac-vu.ps1 đã tạo lại tác vụ ở trạng thái bật và hub đang chạy, không đụng nữa.
  // Tác vụ còn tắt nghĩa là đã huỷ, lỗi giữa chừng hoặc đăng ký không thành.
  if HubDisabled then
    if not HubEnabled then
      Exec('schtasks.exe', '/Change /TN XMCP-Hub /ENABLE', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;
