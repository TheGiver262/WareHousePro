#if VER < EncodeVer(6,5,0,0)
  #error Inno Setup 6.5 or newer is required.
#endif

#ifndef MyAppVersion
  #define MyAppVersion "1.3.0"
#endif
#ifndef MySchemaRelease
#define MySchemaRelease 12
#endif
#ifndef PublishDir
  #define PublishDir "..\artifacts\publish\win-x64"
#endif
#ifndef SetupHelperDir
  #define SetupHelperDir "..\artifacts\setup-helper"
#endif
#ifndef PayloadManifest
  #define PayloadManifest "..\artifacts\warepro-payload.json"
#endif

#define MyAppName "WarePro"
#define MyAppPublisher "WarePro"
#define MyAppExeName "WarePro.exe"

[Setup]
AppId={{47F3016C-70E3-4BEE-A4AF-6934F7CB7626}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppUpdatesURL=https://github.com/TheGiver262/WareHousePro/releases
DefaultDirName={autopf64}\WarePro
DefaultGroupName=WarePro
DisableProgramGroupPage=auto
OutputDir=..\artifacts\installer
OutputBaseFilename=WarePro-Setup
SetupIconFile=..\WarePro.Desktop\Assets\WarePro.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
CloseApplications=yes
RestartApplications=no
AppMutex=WarePro.MainWindow
SetupMutex=Global\WarePro.InstallationTransaction
UsePreviousAppDir=yes
UsePreviousGroup=yes
SetupLogging=yes
VersionInfoVersion={#MyAppVersion}.0
VersionInfoProductVersion={#MyAppVersion}
MinVersion=10.0.17763

; full tự cài SQL Express; app-only chỉ cấu hình kết nối tới SQL Server đã có.
[Languages]
Name: "vi"; MessagesFile: "compiler:Default.isl,languages\Vietnamese.isl"
Name: "en"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
vi.WpServerType=Máy chủ dữ liệu (SQL Server + WarePro)
en.WpServerType=Data server (SQL Server + WarePro)
vi.WpClientType=Máy trạm WarePro (dùng máy chủ có sẵn)
en.WpClientType=WarePro workstation (connect to an existing server)
vi.WpStandaloneType=Một máy độc lập (WarePro + SQL Server)
en.WpStandaloneType=Standalone computer (WarePro + SQL Server)
vi.WpAppComponent=phần mềm WarePro
en.WpAppComponent=WarePro application
vi.WpDesktopIcon=tạo biểu tượng ngoài màn hình
en.WpDesktopIcon=Create a desktop icon
vi.WpOptions=tùy chọn:
en.WpOptions=Options:
vi.WpLaunchApp=mở WarePro
en.WpLaunchApp=Launch WarePro
vi.WpResumeStateError=không lưu được trạng thái tiếp tục cài đặt sau khi khởi động lại.
en.WpResumeStateError=Could not save the installation state for resuming after restart.
vi.WpSqlConnectionTitle=kết nối SQL Server
en.WpSqlConnectionTitle=SQL Server connection
vi.WpSqlConnectionSubtitle=nhập máy chủ và cơ sở dữ liệu WarePro
en.WpSqlConnectionSubtitle=Enter the WarePro server and database
vi.WpSqlConnectionDescription=trình cài đặt sẽ kiểm tra kết nối trước khi lưu cấu hình.
en.WpSqlConnectionDescription=Setup checks the connection before saving configuration.
vi.WpServerLabel=máy chủ:
en.WpServerLabel=Server:
vi.WpDatabaseLabel=cơ sở dữ liệu:
en.WpDatabaseLabel=Database:
vi.WpAuthTitle=kiểu đăng nhập SQL Server
en.WpAuthTitle=SQL Server authentication
vi.WpAuthSubtitle=chọn cách WarePro kết nối cơ sở dữ liệu
en.WpAuthSubtitle=Choose how WarePro connects to the database
vi.WpAuthDescription=mật khẩu SQL không được ghi vào bộ cài hoặc file cấu hình.
en.WpAuthDescription=The SQL password is not stored in the installer or configuration file.
vi.WpSqlAuthOption=SQL Server Authentication (nhập credential ở lần chạy đầu)
en.WpSqlAuthOption=SQL Server authentication (enter credentials on first launch)
vi.WpDataTitle=dữ liệu khởi tạo
en.WpDataTitle=Initial data
vi.WpDataSubtitle=chọn dữ liệu cho máy chủ WarePro
en.WpDataSubtitle=Choose the initial data for the WarePro server
vi.WpDataDescription=Production tạo database trống. Demo chỉ nạp dữ liệu mẫu khi được chọn rõ ràng.
en.WpDataDescription=Production creates an empty database. Demo loads sample data only when explicitly selected.
vi.WpProductionOption=Production (database trống)
en.WpProductionOption=Production (empty database)
vi.WpDemoOption=Demo (nạp dữ liệu mẫu)
en.WpDemoOption=Demo (load sample data)
vi.WpLanTitle=kết nối LAN SQL Server
en.WpLanTitle=SQL Server LAN connection
vi.WpLanSubtitle=cấu hình endpoint LAN cho WarePro
en.WpLanSubtitle=Configure the LAN endpoint for WarePro
vi.WpLanDescription=Chỉ mở TCP cho LocalSubnet. Không mở SQL Server ra Internet.
en.WpLanDescription=Allow TCP access from the local subnet only. Do not expose SQL Server to the internet.
vi.WpLanEnable=cho phép máy trạm trong LocalSubnet kết nối SQL Server
en.WpLanEnable=Allow workstations on the local subnet to connect to SQL Server
vi.WpAdminTitle=tài khoản quản trị WarePro
en.WpAdminTitle=WarePro administrator account
vi.WpAdminSubtitle=tạo mật khẩu ban đầu cho tài khoản admin
en.WpAdminSubtitle=Create the initial administrator password
vi.WpAdminDescription=mật khẩu cần ít nhất 12 ký tự và phải đổi sau lần đăng nhập đầu.
en.WpAdminDescription=The password must contain at least 12 characters and must be changed at first sign-in.
vi.WpAdminPassword=mật khẩu admin:
en.WpAdminPassword=Administrator password:
vi.WpPasswordShort=Mật khẩu quản trị cần ít nhất 12 ký tự và không quá 72 byte UTF-8.
en.WpPasswordShort=Use at least 12 characters and at most 72 UTF-8 bytes for the administrator password.
vi.WpServerRequired=hãy nhập máy chủ SQL Server.
en.WpServerRequired=Enter the SQL Server hostname.
vi.WpDatabaseRequired=hãy nhập tên cơ sở dữ liệu.
en.WpDatabaseRequired=Enter the database name.
vi.WpPortRange=TCP port phải nằm trong khoảng 1024 đến 65535.
en.WpPortRange=The TCP port must be between 1024 and 65535.
vi.WpLanError=không cấu hình được endpoint SQL LAN (mã %d).
en.WpLanError=Could not configure the SQL Server LAN endpoint (code %d).
vi.WpSecretWriteError=không ghi được mật khẩu admin tạm.
vi.WpSecretInvalidError=Tệp mật khẩu quản trị không hợp lệ. Dùng UTF-8, từ 12 ký tự đến 72 byte; chỉ tài khoản cài đặt, SYSTEM và Administrators được phép truy cập.
en.WpSecretInvalidError=Invalid administrator password file. Use UTF-8, at least 12 characters, up to 72 bytes and a private ACL for the installer user, SYSTEM or Administrators.
en.WpSecretWriteError=Could not write the temporary administrator password.
vi.WpSecretMissingError=không tìm thấy file mật khẩu admin tạm đã cấp.
en.WpSecretMissingError=The provided temporary administrator password file was not found.
vi.WpSecretProtectError=không bảo vệ được file mật khẩu admin tạm.
en.WpSecretProtectError=Could not protect the temporary administrator password file.
vi.WpUpgradeConfigMissing=không tìm thấy cấu hình WarePro hiện tại; không thể xác định database cần nâng cấp.
en.WpUpgradeConfigMissing=Existing WarePro configuration was not found; the database to upgrade cannot be identified.
vi.WpTempConfigError=không ghi được cấu hình tạm (mã %d).
en.WpTempConfigError=Could not write the temporary configuration (code %d).
vi.WpSqlInstanceMissing=không tìm thấy SQLEXPRESS đang chạy (mã %d).
en.WpSqlInstanceMissing=Could not find the running SQLEXPRESS instance (code %d).
vi.WpSqlNotReady=SQL Server chưa sẵn sàng (mã %d).
en.WpSqlNotReady=SQL Server is not ready (code %d).
vi.WpMachineConfigError=không lưu được cấu hình máy (mã %d).
en.WpMachineConfigError=Could not save the machine configuration (code %d).
vi.WpDatabasePrepareError=không chuẩn bị được database (mã %d).
en.WpDatabasePrepareError=Could not prepare the database (code %d).
vi.WpDatabaseRecoveryAttempted=không chuẩn bị được database; đã thử khôi phục (mã %d).
en.WpDatabaseRecoveryAttempted=Could not prepare the database; a recovery attempt was made (code %d).
vi.WpClientConfigMissing=không tìm thấy cấu hình WarePro hiện tại; không thể xác định database cần kết nối.
en.WpClientConfigMissing=Existing WarePro configuration was not found; the target database cannot be identified.
vi.WpClientTempConfigError=không ghi được cấu hình máy trạm tạm (mã %d).
en.WpClientTempConfigError=Could not write the temporary workstation configuration (code %d).
vi.WpClientConfigError=không lưu được cấu hình máy trạm (mã %d).
en.WpClientConfigError=Could not save the workstation configuration (code %d).
vi.WpClientCredentialHint=WarePro sẽ yêu cầu SQL credential ở lần mở WarePro đầu tiên.
en.WpClientCredentialHint=WarePro will ask for SQL credentials on first launch.
vi.WpClientConnectionError=không kết nối được database máy chủ (mã %d).
en.WpClientConnectionError=Could not connect to the server database (code %d).
vi.WpRestartConfigError=không lưu được cấu hình trước khi khởi động lại (mã %d).
en.WpRestartConfigError=Could not save configuration before restart (code %d).
vi.WpFinalizeError=không hoàn tất được database (mã %d); đã thử khôi phục database.
en.WpFinalizeError=Could not finalize the database (code %d); a database recovery attempt was made.
vi.WpBinaryPrepareError=Không thể sao lưu bộ tệp ứng dụng cũ (mã %d). Dừng nâng cấp trước khi thay đổi dữ liệu.
en.WpBinaryPrepareError=Could not safely back up the previous application files (code %d). Upgrade stopped before database changes.
vi.WpBinaryVerifyError=Tệp ứng dụng mới không khớp gói phát hành (mã %d). Đang thực hiện khôi phục.
en.WpBinaryVerifyError=Installed application files do not match the release payload (code %d). Recovery will be attempted.
vi.WpBinaryRecoveryError=Khôi phục ứng dụng chưa hoàn tất (mã %d). Giữ nguyên thư mục bảo vệ ProgramData\WarePro\BinaryCutover; cần quản trị viên kiểm tra trạng thái dữ liệu.
en.WpBinaryRecoveryError=Application recovery is incomplete (code %d). Retain the protected ProgramData\WarePro\BinaryCutover folder and have an administrator verify database state.
vi.WpBinaryCommitError=Dữ liệu đã hoàn tất nâng cấp nhưng bộ sao lưu ứng dụng còn được giữ (mã %d). Không khôi phục tệp ứng dụng cũ; cần quản trị viên kiểm tra.
en.WpBinaryCommitError=Database upgrade is finalized but the application recovery backup remains (code %d). Do not restore old application files; administrator review is required.
vi.WpBinaryRecoveryCompleted=Khôi phục được kiểm tra thành công. Đóng bộ cài này; nếu cần, chạy lại nâng cấp bình thường. Không cài thêm tệp trong chế độ khôi phục.
en.WpBinaryRecoveryCompleted=Recovery verified successfully. Close this installer; if needed, rerun a normal upgrade. Recovery mode does not install additional files.
vi.WpRemoveLocalData=Xóa cấu hình và bộ nhớ đệm cục bộ (vẫn giữ cơ sở dữ liệu và thông tin xác thực)
en.WpRemoveLocalData=Remove local configuration and cache (keep the database and credentials)
vi.WpSqlDownloadProgress=Đang tải SQL Server Express: %d%%
en.WpSqlDownloadProgress=Downloading SQL Server Express: %d%%
vi.WpSqlDownloading=Đang tải SQL Server Express...
en.WpSqlDownloading=Downloading SQL Server Express...
vi.WpSqlVersionError=SQLEXPRESS hiện có không phải SQL Server 2022 Express hoặc mới hơn.
en.WpSqlVersionError=The existing SQLEXPRESS instance is not SQL Server 2022 Express or later.
vi.WpSqlAlreadyInstalled=SQLEXPRESS đã đúng phiên bản; bỏ qua cài SQL.
en.WpSqlAlreadyInstalled=SQLEXPRESS is already a supported version; skipping SQL installation.
vi.WpSqlBootstrapSignature=Chữ ký bootstrapper SQL Server không hợp lệ.
en.WpSqlBootstrapSignature=The SQL Server bootstrapper signature is not valid.
vi.WpSqlMediaError=Không tải được media SQL Server Express.
en.WpSqlMediaError=Could not download the SQL Server Express installation media.
vi.WpSqlPackageMissing=Không tìm thấy gói SQLEXPR_x64_ENU.exe đã tải.
en.WpSqlPackageMissing=The downloaded SQLEXPR_x64_ENU.exe package was not found.
vi.WpSqlPackageSignature=Chữ ký gói SQL Server Express không hợp lệ.
en.WpSqlPackageSignature=The SQL Server Express package signature is not valid.
vi.WpSqlInstallError=SQL Server Express cài đặt không thành công.
en.WpSqlInstallError=SQL Server Express installation failed.

[Types]
Name: "server"; Description: "{cm:WpServerType}"
Name: "client"; Description: "{cm:WpClientType}"
Name: "standalone"; Description: "{cm:WpStandaloneType}"

[Components]
Name: "application"; Description: "{cm:WpAppComponent}"; Types: server client standalone; Flags: fixed
Name: "sql"; Description: "SQL Server Express 2022"; Types: server standalone
[Tasks]
Name: "desktopicon"; Description: "{cm:WpDesktopIcon}"; GroupDescription: "{cm:WpOptions}"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SetupHelperDir}\*"; DestDir: "{app}\Setup"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SetupHelperDir}\*"; Flags: dontcopy recursesubdirs createallsubdirs
Source: "{#PayloadManifest}"; DestDir: "{app}"; DestName: "warepro-payload.json"; Flags: ignoreversion
Source: "{#PayloadManifest}"; DestName: "warepro-payload.json"; Flags: dontcopy

[Icons]
Name: "{group}\WarePro"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\WarePro"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:WpLaunchApp}"; Flags: postinstall nowait skipifsilent; Check: CanLaunchWarePro

[Code]
const
  ServerMode = 'server';
  ClientMode = 'client';
  StandaloneMode = 'standalone';
  FullMode = 'full';
  AppOnlyMode = 'app-only';
  DefaultServer = '.\SQLEXPRESS';
  DefaultDatabase = 'ProductManagementDb';
  MachineLogDirectory = '{commonappdata}\WarePro\InstallerLogs';
  PendingFullInstall = 'SOFTWARE\WarePro\Installer';

var
  ConnectionPage: TInputQueryWizardPage;
  AuthenticationPage: TInputOptionWizardPage;
  InitialDataPage: TInputOptionWizardPage;
  LanPage: TInputQueryWizardPage;
  EnableLanCheckBox: TNewCheckBox;
  BootstrapPage: TInputQueryWizardPage;
  RemoveLocalDataCheckBox: TNewCheckBox;
  SqlRestartRequired: Boolean;
  InstallReady: Boolean;
  UpgradeMode: Boolean;
  ResumeFullMode: Boolean;
  DatabasePrepared: Boolean;
  DatabaseCutoverStarted: Boolean;
  DatabaseFinalized: Boolean;
  BinaryPrepared: Boolean;
  BinaryCommitted: Boolean;
  DatabaseRollbackSafe: Boolean;
  BinaryRecoveryCommand: String;
  UninstallMutexHandle: THandle;
  HelperExecutable: String;
  OwnBootstrapStage: Boolean;

// lần chạy tiếp sau restart giữ full mode; upgrade chỉ thay ứng dụng và nâng schema hiện có.
function RequestedSetupType: String;
var
  RequestedType: String;
begin
  RequestedType := ExpandConstant('{param:TYPE|}');
  if RequestedType = '' then
  begin
    if UpgradeMode then
      RequestedType := ClientMode
    else if ResumeFullMode then
      RequestedType := StandaloneMode
    else
      RequestedType := WizardSetupType(False);
  end;

  if CompareText(RequestedType, FullMode) = 0 then
    Result := StandaloneMode
  else if CompareText(RequestedType, AppOnlyMode) = 0 then
    Result := ClientMode
  else
    Result := RequestedType;
end;

function IsServerRole: Boolean;
begin
  Result := CompareText(RequestedSetupType, ServerMode) = 0;
end;

function IsClientRole: Boolean;
begin
  Result := CompareText(RequestedSetupType, ClientMode) = 0;
end;

function IsStandaloneRole: Boolean;
begin
  Result := CompareText(RequestedSetupType, StandaloneMode) = 0;
end;

function ShouldProvisionDatabase: Boolean;
begin
  Result := IsServerRole or IsStandaloneRole;
end;

function ShouldEnableLan: Boolean;
begin
  Result := ShouldProvisionDatabase and EnableLanCheckBox.Checked;
end;

function SelectedLanPort: Integer;
begin
  Result := StrToIntDef(Trim(LanPage.Values[0]), 0);
end;

function IsFullMode: Boolean;
begin
  Result := ShouldProvisionDatabase;
end;

function IsAppOnlyMode: Boolean;
begin
  Result := IsClientRole;
end;
#include "includes\SqlExpress2022.iss"

function ParameterOrDefault(const Name, DefaultValue: String): String;
var
  Index: Integer;
  Prefix: String;
begin
  Prefix := '/' + Uppercase(Name) + '=';
  Result := DefaultValue;
  for Index := 1 to ParamCount do
    if Pos(Prefix, Uppercase(ParamStr(Index))) = 1 then
    begin
      Result := Copy(ParamStr(Index), Length(Prefix) + 1, MaxInt);
      Exit;
    end;
end;

function ReadPendingFullInstall: Boolean;
var
  Value: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM64, PendingFullInstall, 'Pending', Value) and
    (Value = 1);
end;

procedure WritePendingFullInstall;
begin
  if not RegWriteDWordValue(HKLM64, PendingFullInstall, 'Pending', 1) or
     not RegWriteDWordValue(HKLM64, PendingFullInstall, 'LanEnabled', Ord(ShouldEnableLan)) or
     not RegWriteStringValue(HKLM64, PendingFullInstall, 'LanPort', IntToStr(SelectedLanPort)) then
    RaiseException(CustomMessage('WpResumeStateError'));
end;

procedure ClearPendingFullInstall;
begin
  RegDeleteValue(HKLM64, PendingFullInstall, 'Pending');
  RegDeleteValue(HKLM64, PendingFullInstall, 'LanEnabled');
  RegDeleteValue(HKLM64, PendingFullInstall, 'LanPort');
end;

function ReadPendingLanEnabled: Boolean; forward;
function RunSetupHelper(const Arguments: String; var ExitCode: Integer): Boolean; forward;
procedure ConfigureLanEndpoint; forward;
function PreviousInstallExists: Boolean;
var
  InstallLocation: String;
begin
  Result := RegQueryStringValue(
    HKLM64,
    'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{47F3016C-70E3-4BEE-A4AF-6934F7CB7626}_is1',
    'InstallLocation',
    InstallLocation);
  if not Result then
    Result := FileExists(ExpandConstant('{autopf64}\WarePro\WarePro.exe'));
end;

procedure InitializeWizard;
var
  Authentication: String;
  ResumeLanPort: String;
  RequestedMode: String;
begin
  ResumeFullMode := ReadPendingFullInstall;
  RequestedMode := ParameterOrDefault('WAREPROMODE', '');
  if CompareText(RequestedMode, 'rollback-binary-recovery') = 0 then
    BinaryRecoveryCommand := 'rollback-binary-cutover'
  else if CompareText(RequestedMode, 'finalize-binary-recovery') = 0 then
    BinaryRecoveryCommand := 'finalize-binary-cutover';
  UpgradeMode := (not ResumeFullMode) and
    ((BinaryRecoveryCommand <> '') or (CompareText(RequestedMode, 'upgrade') = 0) or
    PreviousInstallExists);

  ConnectionPage := CreateInputQueryPage(
    wpSelectTasks,
    CustomMessage('WpSqlConnectionTitle'),
    CustomMessage('WpSqlConnectionSubtitle'),
    CustomMessage('WpSqlConnectionDescription'));
  ConnectionPage.Add(CustomMessage('WpServerLabel'), False);
  ConnectionPage.Add(CustomMessage('WpDatabaseLabel'), False);
  ConnectionPage.Values[0] := ParameterOrDefault('WAREPROSERVER', DefaultServer);
  ConnectionPage.Values[1] := ParameterOrDefault('WAREPRODATABASE', DefaultDatabase);

  AuthenticationPage := CreateInputOptionPage(
    ConnectionPage.ID,
    CustomMessage('WpAuthTitle'),
    CustomMessage('WpAuthSubtitle'),
    CustomMessage('WpAuthDescription'),
    True,
    False);
  AuthenticationPage.Add('Windows Authentication');
  AuthenticationPage.Add(CustomMessage('WpSqlAuthOption'));
  Authentication := ParameterOrDefault('WAREPROAUTH', 'Windows');
  AuthenticationPage.SelectedValueIndex := 0;
  if CompareText(Authentication, 'SqlPassword') = 0 then
    AuthenticationPage.SelectedValueIndex := 1;

  InitialDataPage := CreateInputOptionPage(
    AuthenticationPage.ID,
    CustomMessage('WpDataTitle'),
    CustomMessage('WpDataSubtitle'),
    CustomMessage('WpDataDescription'),
    True,
    False);
  InitialDataPage.Add(CustomMessage('WpProductionOption'));
  InitialDataPage.Add(CustomMessage('WpDemoOption'));
  InitialDataPage.SelectedValueIndex := 0;
  if CompareText(ParameterOrDefault('WAREPROINITIALDATA', 'None'), 'Demo') = 0 then
    InitialDataPage.SelectedValueIndex := 1;
  LanPage := CreateInputQueryPage(
    InitialDataPage.ID,
    CustomMessage('WpLanTitle'),
    CustomMessage('WpLanSubtitle'),
    CustomMessage('WpLanDescription'));
  LanPage.Add('TCP port:', False);
  LanPage.Values[0] := ParameterOrDefault('WAREPROLANPORT', '1433');
  EnableLanCheckBox := TNewCheckBox.Create(LanPage.Surface);
  EnableLanCheckBox.Parent := LanPage.Surface;
  EnableLanCheckBox.Left := 0;
  EnableLanCheckBox.Top := ScaleY(42);
  EnableLanCheckBox.Width := LanPage.Surface.Width;
  EnableLanCheckBox.Caption := CustomMessage('WpLanEnable');
  EnableLanCheckBox.Checked := not SqlInstanceExists;
  if ResumeFullMode then
  begin
    if RegQueryStringValue(HKLM64, PendingFullInstall, 'LanPort', ResumeLanPort) then
      LanPage.Values[0] := ResumeLanPort;
    EnableLanCheckBox.Checked := ReadPendingLanEnabled;
  end;
  if CompareText(ParameterOrDefault('WAREPROLAN', ''), 'true') = 0 then
    EnableLanCheckBox.Checked := True
  else if CompareText(ParameterOrDefault('WAREPROLAN', ''), 'false') = 0 then
    EnableLanCheckBox.Checked := False;
  BootstrapPage := CreateInputQueryPage(
    AuthenticationPage.ID,
    CustomMessage('WpAdminTitle'),
    CustomMessage('WpAdminSubtitle'),
    CustomMessage('WpAdminDescription'));
  BootstrapPage.Add(CustomMessage('WpAdminPassword'), True);
end;

function SuppliedBootstrapPath: String;
begin
  Result := ExpandConstant('{param:WAREPROBOOTSTRAPSECRETFILE|}');
end;

function UseBootstrapFile: Boolean;
begin
  Result := (not UpgradeMode) and ShouldProvisionDatabase and (SuppliedBootstrapPath <> '');
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result :=
    ((PageID = BootstrapPage.ID) and UseBootstrapFile) or
    (UpgradeMode and
      ((PageID = wpSelectComponents) or (PageID = ConnectionPage.ID) or
       (PageID = AuthenticationPage.ID) or (PageID = InitialDataPage.ID) or
       (PageID = LanPage.ID) or (PageID = BootstrapPage.ID))) or
    (ShouldProvisionDatabase and
      ((PageID = ConnectionPage.ID) or (PageID = AuthenticationPage.ID))) or
    (IsClientRole and
      ((PageID = InitialDataPage.ID) or (PageID = LanPage.ID) or
       (PageID = BootstrapPage.ID)));
end;
function IsBootstrapPasswordUiValid(const Value: String): Boolean;
begin
  Result := False;
  if Length(Value) < 12 then
    Exit;
  // A leading U+FEFF is ambiguous with an optional UTF-8 BOM in a password file.
  Result := (Ord(Value[1]) <> $FEFF) and (Length(Utf8Encode(Value)) <= 72);
end;
function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (CurPageID = BootstrapPage.ID) and (not UpgradeMode) and ShouldProvisionDatabase and (not UseBootstrapFile) then
  begin
    if not IsBootstrapPasswordUiValid(BootstrapPage.Values[0]) then
    begin
      SuppressibleMsgBox(CustomMessage('WpPasswordShort'), mbError, MB_OK, IDOK);
      Result := False;
    end;
    Exit;
  end;

  if CurPageID = ConnectionPage.ID then
  begin
    if Trim(ConnectionPage.Values[0]) = '' then
    begin
      SuppressibleMsgBox(CustomMessage('WpServerRequired'), mbError, MB_OK, IDOK);
      Result := False;
    end
    else if Trim(ConnectionPage.Values[1]) = '' then
    begin
      SuppressibleMsgBox(CustomMessage('WpDatabaseRequired'), mbError, MB_OK, IDOK);
      Result := False;
    end;
  end
  else if (CurPageID = LanPage.ID) and EnableLanCheckBox.Checked and
      ((StrToIntDef(Trim(LanPage.Values[0]), 0) < 1024) or
       (StrToIntDef(Trim(LanPage.Values[0]), 0) > 65535)) then
  begin
    SuppressibleMsgBox(CustomMessage('WpPortRange'), mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

function SelectedServer: String;
begin
  if ShouldProvisionDatabase then
    Result := DefaultServer
  else
    Result := Trim(ConnectionPage.Values[0]);
end;

function SelectedDatabase: String;
begin
  if ShouldProvisionDatabase then
    Result := DefaultDatabase
  else
    Result := Trim(ConnectionPage.Values[1]);
end;

function SelectedAuthentication: String;
begin
  if ShouldProvisionDatabase or (AuthenticationPage.SelectedValueIndex = 0) then
    Result := 'Windows'
  else
    Result := 'SqlPassword';
end;

function SelectedDeploymentRole: String;
begin
  if IsServerRole then
    Result := 'Server'
  else if IsStandaloneRole then
    Result := 'Standalone'
  else
    Result := 'Client';
end;

function SelectedInitialDataProfile: String;
begin
  if ShouldProvisionDatabase and (InitialDataPage.SelectedValueIndex = 1) then
    Result := 'Demo'
  else
    Result := 'None';
end;

function ReadPendingLanEnabled: Boolean;
var
  Value: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM64, PendingFullInstall, 'LanEnabled', Value) and
    (Value = 1);
end;

procedure ConfigureLanEndpoint;
var
  ExitCode: Integer;
begin
  if not ShouldEnableLan then
    Exit;

  if not RunSetupHelper(
      'configure-lan --instance SQLEXPRESS --port ' + IntToStr(SelectedLanPort) +
      ' --scope LocalSubnet',
      ExitCode) or (ExitCode <> 0) then
    RaiseException(Format(CustomMessage('WpLanError'), [ExitCode]));
end;
function HelperLogPath: String;
begin
  Result := ExpandConstant(MachineLogDirectory + '\setup-helper.log');
end;

function RunSetupHelper(const Arguments: String; var ExitCode: Integer): Boolean;
begin
  ForceDirectories(ExpandConstant(MachineLogDirectory));
  Result := Exec(
    HelperExecutable,
    Arguments + ' --log ' + AddQuotes(HelperLogPath),
    ExtractFileDir(HelperExecutable),
    SW_HIDE,
    ewWaitUntilTerminated,
    ExitCode);
end;

function WriteConfiguration(const Path: String; var ExitCode: Integer): Boolean;
var
  Arguments: String;
begin
  Arguments :=
    'write-config --server ' + AddQuotes(SelectedServer) +
    ' --database ' + AddQuotes(SelectedDatabase) +
    ' --auth ' + SelectedAuthentication +
    ' --role ' + SelectedDeploymentRole +
    ' --initial-data ' + SelectedInitialDataProfile +
    (' --encrypt ' + ParameterOrDefault('WAREPROENCRYPT', 'false')) +
    ' --config ' + AddQuotes(Path);
  Result := RunSetupHelper(Arguments, ExitCode) and (ExitCode = 0);
end;

function TestConfiguration(const Path, ModeSwitch: String; var ExitCode: Integer): Boolean;
begin
  Result := RunSetupHelper(
    'test-connection --config ' + AddQuotes(Path) + ' ' + ModeSwitch,
    ExitCode) and (ExitCode = 0);
end;

function BootstrapSecretPath: String;
begin
  // Only this Inno-owned path may be written, consumed or removed.
  Result := ExpandConstant('{tmp}\warepro-bootstrap.secret');
end;

procedure CleanupBootstrapStage;
begin
  if OwnBootstrapStage then
    if (not FileExists(BootstrapSecretPath)) or DeleteFile(BootstrapSecretPath) then
      OwnBootstrapStage := False;
end;

procedure StageBootstrapSecret;
var
  ExitCode: Integer;
  SecretPath, AclArguments, Arguments: String;
begin
  SecretPath := BootstrapSecretPath;
  if OwnBootstrapStage then
    CleanupBootstrapStage;
  if FileExists(SecretPath) then
    RaiseException(CustomMessage('WpSecretWriteError'));
  if UseBootstrapFile and (not FileExists(SuppliedBootstrapPath)) then
    RaiseException(CustomMessage('WpSecretMissingError'));
  if not SaveStringToFile(SecretPath, '', False) then
    RaiseException(CustomMessage('WpSecretWriteError'));
  OwnBootstrapStage := True;
  AclArguments := AddQuotes(SecretPath) +
    ' /inheritance:r /grant:r *S-1-5-18:F *S-1-5-32-544:F ' +
    AddQuotes(GetUserNameString + ':F');
  if not Exec(ExpandConstant('{sys}\icacls.exe'), AclArguments, '', SW_HIDE,
      ewWaitUntilTerminated, ExitCode) or (ExitCode <> 0) then
    RaiseException(CustomMessage('WpSecretProtectError'));
  if UseBootstrapFile then
    Arguments := 'validate-bootstrap --bootstrap-secret-file ' + AddQuotes(SuppliedBootstrapPath) +
      ' --stage-file ' + AddQuotes(SecretPath)
  else
  begin
    if not IsBootstrapPasswordUiValid(BootstrapPage.Values[0]) then
      RaiseException(CustomMessage('WpPasswordShort'));
    if not SaveStringToFile(SecretPath, Utf8Encode(BootstrapPage.Values[0]), False) then
      RaiseException(CustomMessage('WpSecretWriteError'));
    Arguments := 'validate-bootstrap --bootstrap-secret-file ' + AddQuotes(SecretPath);
  end;
  if not RunSetupHelper(Arguments, ExitCode) or (ExitCode <> 0) then
    RaiseException(CustomMessage('WpSecretInvalidError'));
end;

function RollbackDatabaseCutover(var ExitCode: Integer): Boolean; forward;

function RunBinaryCutover(const Command: String; var ExitCode: Integer): Boolean;
var
  Arguments: String;
begin
  { Never execute the replaced/partially rolled-back installed runtime. }
  HelperExecutable := ExpandConstant('{tmp}\WarePro.SetupHelper.exe');
  Arguments := Command + ' --install-root ' + AddQuotes(ExpandConstant('{app}')) +
    ' --app-version {#MyAppVersion} --expected-schema {#MySchemaRelease}';
  if CompareText(Command, 'prepare-binary-cutover') = 0 then
    Arguments := Arguments + ' --manifest ' + AddQuotes(ExpandConstant('{tmp}\warepro-payload.json'));
  Result := RunSetupHelper(Arguments, ExitCode) and (ExitCode = 0);
end;

procedure PrepareDatabaseCutover;
var
  StagingConfig: String;
  FinalConfig: String;
  ConfigToTest: String;
  Arguments: String;
  ExitCode: Integer;
  RollbackCode: Integer;
begin
  // kiểm tra đúng cấu hình sẽ dùng trước khi prepare để không nâng nhầm database.
  StagingConfig := ExpandConstant('{tmp}\warepro.settings.json');
  FinalConfig := ExpandConstant('{commonappdata}\WarePro\Config\warepro.settings.json');

  if UpgradeMode or ResumeFullMode then
  begin
    if not FileExists(FinalConfig) then
      RaiseException(CustomMessage('WpUpgradeConfigMissing'));
    ConfigToTest := FinalConfig;
  end
  else
  begin
    if not WriteConfiguration(StagingConfig, ExitCode) then
      RaiseException(Format(CustomMessage('WpTempConfigError'), [ExitCode]));
    ConfigToTest := StagingConfig;
  end;

  if ShouldProvisionDatabase then
  begin
    if not RunSetupHelper(
        'detect-sql --instance ' + AddQuotes(DefaultServer),
        ExitCode) or (ExitCode <> 0) then
      RaiseException(Format(CustomMessage('WpSqlInstanceMissing'), [ExitCode]));
    if not TestConfiguration(ConfigToTest, '--mode full', ExitCode) then
      RaiseException(Format(CustomMessage('WpSqlNotReady'), [ExitCode]));
  end;
  if CompareText(ConfigToTest, StagingConfig) = 0 then
    if not WriteConfiguration(FinalConfig, ExitCode) then
      RaiseException(Format(CustomMessage('WpMachineConfigError'), [ExitCode]));

  Arguments :=
    'prepare-database --config ' + AddQuotes(FinalConfig) +
    ' --app-version {#MyAppVersion} --expected-schema {#MySchemaRelease}';
  if not UpgradeMode then
  begin
    Arguments := Arguments + ' --bootstrap-secret-file ' + AddQuotes(BootstrapSecretPath);
  end;

  // đặt cờ trước prepare để nhánh lỗi và DeinitializeSetup biết cần thử rollback.
  DatabaseCutoverStarted := True;
  DatabaseRollbackSafe := False;
  try
    try
      if not RunSetupHelper(Arguments, ExitCode) or (ExitCode <> 0) then
        RaiseException(Format(CustomMessage('WpDatabasePrepareError'), [ExitCode]));
    finally
      CleanupBootstrapStage;
    end;
    DatabasePrepared := True;
    if not UpgradeMode then
      BootstrapPage.Values[0] := '';
  except
    DatabaseRollbackSafe := RollbackDatabaseCutover(RollbackCode);
    DatabaseCutoverStarted := not DatabaseRollbackSafe;
    RaiseException(Format(CustomMessage('WpDatabaseRecoveryAttempted'), [RollbackCode]));
  end;
end;

function FinalizeDatabaseCutover(var ExitCode: Integer): Boolean;
begin
  Result := RunSetupHelper(
    'finalize-database --config ' +
      AddQuotes(ExpandConstant('{commonappdata}\WarePro\Config\warepro.settings.json')) +
      ' --app-version {#MyAppVersion} --expected-schema {#MySchemaRelease}',
    ExitCode) and (ExitCode = 0);
end;

function RollbackDatabaseCutover(var ExitCode: Integer): Boolean;
begin
  if BinaryPrepared then
  begin
    Result := RunBinaryCutover('rollback-database-bound', ExitCode);
    Exit;
  end;
  Result := RunSetupHelper(
    'rollback-database --config ' +
      AddQuotes(ExpandConstant('{commonappdata}\WarePro\Config\warepro.settings.json')) +
      ' --app-version {#MyAppVersion} --expected-schema {#MySchemaRelease}',
    ExitCode) and (ExitCode = 0);
end;
procedure PrepareClientInstall;
var
  StagingConfig: String;
  FinalConfig: String;
  ExitCode: Integer;
begin
  FinalConfig := ExpandConstant('{commonappdata}\WarePro\Config\warepro.settings.json');
  if UpgradeMode then
  begin
    if not FileExists(FinalConfig) then
      RaiseException(CustomMessage('WpClientConfigMissing'));
    Exit;
  end;

  StagingConfig := ExpandConstant('{tmp}\warepro.settings.json');
  if not WriteConfiguration(StagingConfig, ExitCode) then
    RaiseException(Format(CustomMessage('WpClientTempConfigError'), [ExitCode]));

  if CompareText(SelectedAuthentication, 'SqlPassword') = 0 then
  begin
    if not WriteConfiguration(FinalConfig, ExitCode) then
      RaiseException(Format(CustomMessage('WpClientConfigError'), [ExitCode]));
    SuppressibleMsgBox(
      CustomMessage('WpClientCredentialHint'),
      mbInformation,
      MB_OK,
      IDOK);
    Exit;
  end;

  if not TestConfiguration(StagingConfig, '--mode app-only', ExitCode) then
    RaiseException(Format(CustomMessage('WpClientConnectionError'), [ExitCode]));
  if not WriteConfiguration(FinalConfig, ExitCode) then
    RaiseException(Format(CustomMessage('WpClientConfigError'), [ExitCode]));
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  ExtractTemporaryFiles('*');
  HelperExecutable := ExpandConstant('{tmp}\WarePro.SetupHelper.exe');

  if BinaryRecoveryCommand <> '' then
  begin
    { Explicit admin recovery only. Never continue to [Files] after recovery. }
    NeedsRestart := False;
    if RunBinaryCutover(BinaryRecoveryCommand, ExitCode) then
      Result := CustomMessage('WpBinaryRecoveryCompleted')
    else
      Result := Format(CustomMessage('WpBinaryRecoveryError'), [ExitCode]);
    Exit;
  end;

  { Prevent a fresh/resume path from bypassing a protected unfinished binary transaction. }
  if not RunBinaryCutover('check-binary-cutover', ExitCode) then
  begin
    Result := Format(CustomMessage('WpBinaryRecoveryError'), [ExitCode]);
    Exit;
  end;

  if UpgradeMode then
  begin
    NeedsRestart := False;
    DatabaseRollbackSafe := True;
    if not RunBinaryCutover('prepare-binary-cutover', ExitCode) then
    begin
      Result := Format(CustomMessage('WpBinaryPrepareError'), [ExitCode]);
      Exit;
    end;
    BinaryPrepared := True;
    PrepareDatabaseCutover;
  end
  else if ShouldProvisionDatabase then
  begin
    StageBootstrapSecret;
    if not EnsureSqlExpress(Result) then
      Exit;
    NeedsRestart := SqlRestartRequired;
    if not SqlRestartRequired then
    begin
      PrepareDatabaseCutover;
    end;
  end
  else
  begin
    NeedsRestart := False;
    PrepareClientInstall;
  end;
end;
procedure SaveConfigurationForRestart;
var
  FinalConfig: String;
  ExitCode: Integer;
begin
  FinalConfig := ExpandConstant(
    '{commonappdata}\WarePro\Config\warepro.settings.json');
  if not FileExists(FinalConfig) then
    if not WriteConfiguration(FinalConfig, ExitCode) then
      RaiseException(Format(
        CustomMessage('WpRestartConfigError'), [ExitCode]));
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ExitCode: Integer;
  RollbackCode: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    HelperExecutable := ExpandConstant('{tmp}\WarePro.SetupHelper.exe');
    if SqlRestartRequired then
    begin
      SaveConfigurationForRestart;
      WritePendingFullInstall;
    end
    else if DatabasePrepared then
    begin
      if BinaryPrepared and not RunBinaryCutover('verify-binary-cutover', ExitCode) then
        RaiseException(Format(CustomMessage('WpBinaryVerifyError'), [ExitCode]));
      if not FinalizeDatabaseCutover(ExitCode) then
      begin
        DatabaseRollbackSafe := RollbackDatabaseCutover(RollbackCode);
        DatabaseCutoverStarted := not DatabaseRollbackSafe;
        RaiseException(Format(CustomMessage('WpFinalizeError'), [ExitCode]));
      end;
      DatabaseFinalized := True;
      DatabaseCutoverStarted := False;
      if BinaryPrepared then
      begin
        { Once DB commits, even a failed cleanup must never restore old binaries. }
        if not RunBinaryCutover('finalize-binary-cutover', ExitCode) then
          RaiseException(Format(CustomMessage('WpBinaryCommitError'), [ExitCode]));
        BinaryCommitted := True;
      end;
      ConfigureLanEndpoint;
      ClearPendingFullInstall;
      InstallReady := True;
    end
    else if IsClientRole then
      InstallReady := True;
  end;
end;

procedure DeinitializeSetup;
var
  ExitCode: Integer;
begin
  // khi setup kết thúc, thử xóa file secret đã dùng; nếu cutover chưa finalize thì thử rollback trước khi thoát.
  CleanupBootstrapStage;
  if (DatabasePrepared or DatabaseCutoverStarted) and not DatabaseFinalized then
  begin
    HelperExecutable := ExpandConstant('{tmp}\WarePro.SetupHelper.exe');
    DatabaseRollbackSafe := RollbackDatabaseCutover(ExitCode);
  end;
  if BinaryPrepared and not BinaryCommitted and not DatabaseFinalized then
  begin
    if DatabaseRollbackSafe then
    begin
      { Helper independently checks DB rollback, including a matching finalized receipt. }
      if not RunBinaryCutover('rollback-binary-cutover', ExitCode) then
      begin
        Log(Format(CustomMessage('WpBinaryRecoveryError'), [ExitCode]));
        SuppressibleMsgBox(Format(CustomMessage('WpBinaryRecoveryError'), [ExitCode]), mbError, MB_OK, IDOK);
      end;
    end
    else
    begin
      Log(Format(CustomMessage('WpBinaryRecoveryError'), [ExitCode]));
      SuppressibleMsgBox(Format(CustomMessage('WpBinaryRecoveryError'), [ExitCode]), mbError, MB_OK, IDOK);
    end;
  end;
end;
function NeedRestart: Boolean;
begin
  Result := SqlRestartRequired;
end;

function CanLaunchWarePro: Boolean;
begin
  Result := InstallReady and not SqlRestartRequired;
end;

function CreateWareProInstallMutex(Attributes: Cardinal; InitialOwner: Boolean; Name: String): THandle;
  external 'CreateMutexW@kernel32.dll stdcall';
function WareProMutexLastError: Cardinal;
  external 'GetLastError@kernel32.dll stdcall';
function CloseWareProInstallMutex(Handle: THandle): Boolean;
  external 'CloseHandle@kernel32.dll stdcall';
function WareProGetFileAttributes(Name: String): Cardinal;
  external 'GetFileAttributesW@kernel32.dll stdcall';

function BinaryRecoveryPendingForUninstall: Boolean;
var
  RecoveryPath: String;
  Attributes: Cardinal;
  ErrorCode: Cardinal;
  FindRec: TFindRec;
begin
  Result := True; { default fail closed for unreadable/unexpected recovery state }
  RecoveryPath := ExpandConstant('{commonappdata}\WarePro\BinaryCutover');
  Attributes := WareProGetFileAttributes(RecoveryPath);
  if Attributes = $FFFFFFFF then
  begin
    ErrorCode := WareProMutexLastError;
    Result := (ErrorCode <> 2) and (ErrorCode <> 3);
    Exit;
  end;
  if ((Attributes and $10) = 0) or ((Attributes and $400) <> 0) then Exit;
  if not FindFirst(RecoveryPath + '\*', FindRec) then Exit;
  try
    Result := False;
    repeat
      if (FindRec.Name <> '.') and (FindRec.Name <> '..') then
      begin
        if (CompareText(FindRec.Name, 'transaction.lock') <> 0) or
          ((FindRec.Attributes and ($10 or $400)) <> 0) then
        begin
          Result := True;
          Exit;
        end;
      end;
    until not FindNext(FindRec);
  finally
    FindClose(FindRec);
  end;
end;

function InitializeUninstall: Boolean;
var
  ErrorCode: Cardinal;
begin
  { Claim the same named mutex atomically, then hold it through uninstall. }
  UninstallMutexHandle := CreateWareProInstallMutex(0, False, 'Global\WarePro.InstallationTransaction');
  ErrorCode := WareProMutexLastError;
  Result := (UninstallMutexHandle <> 0) and (ErrorCode <> 183);
  if Result and BinaryRecoveryPendingForUninstall then
  begin
    Result := False;
    SuppressibleMsgBox(Format(CustomMessage('WpBinaryRecoveryError'), [28]), mbError, MB_OK, IDOK);
  end;
  if (not Result) and (UninstallMutexHandle <> 0) then
  begin
    CloseWareProInstallMutex(UninstallMutexHandle);
    UninstallMutexHandle := 0;
  end;
end;

procedure DeinitializeUninstall;
begin
  if UninstallMutexHandle <> 0 then
  begin
    CloseWareProInstallMutex(UninstallMutexHandle);
    UninstallMutexHandle := 0;
  end;
end;

procedure InitializeUninstallProgressForm;
begin
  RemoveLocalDataCheckBox := TNewCheckBox.Create(UninstallProgressForm);
  RemoveLocalDataCheckBox.Parent := UninstallProgressForm;
  RemoveLocalDataCheckBox.Left := UninstallProgressForm.StatusLabel.Left;
  RemoveLocalDataCheckBox.Top := UninstallProgressForm.ProgressBar.Top +
    UninstallProgressForm.ProgressBar.Height + ScaleY(16);
  RemoveLocalDataCheckBox.Width := UninstallProgressForm.StatusLabel.Width;
  RemoveLocalDataCheckBox.Caption :=
    CustomMessage('WpRemoveLocalData');
  RemoveLocalDataCheckBox.Checked := False;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and RemoveLocalDataCheckBox.Checked then
  begin
    DelTree(ExpandConstant('{commonappdata}\WarePro\Config'), True, True, True);
    DelTree(ExpandConstant('{localappdata}\WarePro\Updates'), True, True, True);
    DelTree(ExpandConstant('{localappdata}\WarePro\State'), True, True, True);
  end;
end;
