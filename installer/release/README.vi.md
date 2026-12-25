# WarePro – phát hành thủ công trên Windows

Pipeline local không dùng GitHub Actions; workflow GitHub chỉ còn nút chạy thủ công dự phòng. Script này **không bao giờ tạo tag, push Git, tạo release GitHub, tải package lên hoặc cài phần mềm trên máy đang làm việc**. Không cung cấp mật khẩu thật hay connection string thật cho các test.

## Cách chạy

Cần PowerShell 7, Git, .NET SDK 10.0.405 theo `global.json` (`net10.0-windows`, runtime 10.0.16), Docker Desktop chạy Linux containers. Chạy từ checkout sạch:

~~~powershell
pwsh -NoProfile -File installer/release/Test-WareProReleaseStages.ps1
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode Qa -Through G1
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode Qa -Through G3 -PullSqlImage
~~~

Nếu máy đã có SQL Server image, không cần -PullSqlImage. Khi thiếu image, G2 dừng chứ không tự tải. -PullSqlImage cho phép tải image Microsoft 2022, có thể lớn. Cổng SQL trên localhost được Docker chọn ngẫu nhiên; mật khẩu test tạo ngẫu nhiên; chỉ DB trong container này. Container được dọn trong finally nếu ID và nhãn trùng run. Không dùng docker prune hay xóa resources khác. Nếu mất điện hoặc ngắt process, kiểm tra đúng container theo nhãn warepro.manual.qa trước khi dọn thủ công.

QA offline (chỉ khảo sát, không đủ để phát hành do audit bị tắt):

~~~powershell
$env:NUGET_PACKAGES='F:\WarePro-NuGet-Cache'
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode Qa -Through G1 -OfflineQa -NuGetSource 'F:\WarePro-NuGet-Cache'
~~~

-AllowDirtyQa chỉ dùng trên checkout thử đang soạn patch; receipt đánh dấu dirty, không phải evidence của commit sạch. Không bật test mutating legacy RealDatabase: các test đó gọi cấu hình DB thông thường và không thuộc pipeline.

## Gate bắt buộc

| Gate | Kiểm chứng | Khi chưa đủ |
|---|---|---|
| G0 | commit, checkout sạch, version desktop/helper, schema policy, tracked secret filenames, dependency lockfiles và audit mode | ReleasePrep từ chối khi không có lockfile, pin nhà phát hành hay timestamp service đã duyệt |
| G1 | restore, build bản Release và unit suite desktop, TRX đủ số tối thiểu; không chấp nhận test bị bỏ qua | fail stop |
| G2 | SQL Server 2022 ephemeral: schema/upgrade, SetupHelper, desktop real SQL, quota tối thiểu 25/9/9; toàn bộ TRX phải pass không skip | fail stop; thiếu image/tool đánh dấu blocked |
| G3 | business cycle SQL: purchase→transfer→sale→payment→warranty/repair/replacement và kiểm kê âm/dương cùng ca âm tính; smoke runner WPF thực tế xác nhận commit, version và đổi ngôn ngữ | thiếu runner hoặc evidence không khẳng định được thì blocked, không xem SQL test là GUI test |
| G4 | Build app/helper self-contained, kiểm version/size/hash và SPKI P-256 nhúng, compile bằng Inno Setup engine 6.5+ đã xác minh | Authenticode tùy chọn; không gọi EXE unsigned là đã ký |
| G5 | Test đúng artifact trên Windows VM cô lập, kiểm hash/size/version và Authenticode thật | Không có runner/guest proof được duyệt = Blocked |

G3 runner contract (script nội bộ được review cùng mã nguồn): installer/release/Invoke-WareProWpfSmoke.ps1 -OutputDirectory <run> -Commit <sha> -Version <version> chạy bằng host Windows, dùng **chỉ** SQL QA master truyền trong env; desktop profile/settings và dữ liệu giả riêng; tạo wpf-smoke.json với status=Passed, commit, version, actualWpf=true, languageSwitchVerified=true. Nếu runner chưa có, G3 dừng. Không cho bên ngoài cung cấp file evidence thay cho runner thực thi.

G5 yêu cầu runner VM disposable đã review và tracked, tên/path/GUID do owner duyệt, PSCredential trong process. Trong guest thật test Full, AppOnly, upgrade, ép lỗi và rollback thật của installer (không chỉ snapshot), uninstall, toàn vẹn DB, hash/size/version, Authenticode thực và không rò credential; cuối cùng restore checkpoint. Không nhận proof bên ngoài có sẵn; thiếu runner hoặc guest thật thì Blocked.

ReleasePrep mẫu, **không publish**:

~~~powershell
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode ReleasePrep -Through G5 -IsccPath '<ISCC.exe>' -ReleaseNotesFile '<approved notes>' -VmName 'WarePro-QA-Test' -VmPath '<approved VM path>' -VmId '<approved GUID>' -VmCredential $credential -ConfirmDisposableVm -AllowQaMicrosoftSqlDownload -SqlMediaPath '<SQL Express offline đã xác minh>' -PreviousInstaller '<previous exe>' -PreviousManifestPath '<previous manifest>' -PreviousManifestSignaturePath '<previous sig>'
~~~

ReleasePrep bắt buộc commit sạch đã test, pin SDK/runtime, lockfiles được review và NuGet audit online. Xác thực cập nhật dùng key CNG P-256 nonexportable theo user WarePro.ReleaseSigning.2026.P256 (Microsoft Software Key Storage Provider). SHA256 DER SPKI đã duyệt: 4ac308185dd4055f5b612432fd261df29b5cfeb13c6201e52f800007f1f7b105; public key nhúng trong WarePro. Private key gắn với Windows user/profile này: không reset/xóa hoặc xuất key; nếu mất key, app đã pin không tin key mới, người dùng phải cài lại thủ công qua kênh xác thực. Nếu muốn xoay key, làm bản chuyển tiếp review kỹ bằng key cũ trước khi mất; không đổi pin từ xa âm thầm. Authenticode tùy chọn với thumbprint chính thức, SignTool và timestamp HTTPS RFC3161; không có thì EXE NotSigned, Windows/SmartScreen có thể cảnh báo; không lách cảnh báo hoặc tuyên bố Windows tin cậy.

Chỉ sau G0–G5 đạt và Minh duyệt, publish riêng ký raw UTF-8 manifest bằng key CNG ECDSA P-256 SHA256, DER RFC3279 Base64 canonical tách riêng. Ba assets bắt buộc: WarePro-Setup.exe, warepro-update.json, warepro-update.json.sig. QA/preflight không ký manifest để phát hành.

## Biên nhận và lưu giữ

Mỗi run thư mục riêng artifacts/manual-release/<timestamp>-<id>/receipt.json: stage Passed/Failed/Blocked/NotRun, thời gian, bằng chứng log/TRX + SHA256, version, commit, checksum công cụ, package digest, tình trạng cleanup SQL. Receipt complete=false nếu chỉ chạy một phần; published=false luôn đúng với script. Không suy diễn pass của bước chưa chạy. Log QA không đưa lên public repo; không gửi credential, seed thực, hoặc database backup. Log được lọc password ngẫu nhiên của container trước khi ghi nhận hash. Review lỗi cần dựa trên log local, không copy nguyên log có dữ liệu không cần thiết.

## G5 Windows VM – hợp đồng runner triển khai tiếp

G5 yêu cầu runner VM disposable đã review và tracked, tên/path/GUID do owner duyệt, PSCredential trong process. Trong guest thật test Full, AppOnly, upgrade, ép lỗi và rollback thật của installer (không chỉ snapshot), uninstall, toàn vẹn DB, hash/size/version, Authenticode thực và không rò credential; cuối cùng restore checkpoint. Không nhận proof bên ngoài có sẵn; thiếu runner hoặc guest thật thì Blocked.

~~~powershell
$credential=Get-Credential
pwsh -NoProfile # Khởi động PowerShell 7 trước nếu cần, không truyền credential qua command-line
# Trong phiên PowerShell 7, gọi script trực tiếp:
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode ReleasePrep -Through G5 -IsccPath '<ISCC.exe>' -ReleaseNotesFile '<approved notes>' -VmName 'WarePro-QA-Test' -VmPath '<approved VM path>' -VmId '<approved GUID>' -VmCredential $credential -ConfirmDisposableVm -AllowQaMicrosoftSqlDownload -SqlMediaPath '<SQL Express offline đã xác minh>' -PreviousInstaller '<previous exe>' -PreviousManifestPath '<previous manifest>' -PreviousManifestSignaturePath '<previous sig>'
~~~

Runner bắt buộc có mã nguồn được review và track tại installer/release/Invoke-WareProVmSmoke.ps1, nhận -VmName, -VmPath, -VmId, -VmCredential, -InstallerPath, -PreviousInstallerPath, -OutputDirectory, -Commit, -Version, -ConfirmDisposableVm, -FirstReleaseBootstrap:<bool>, -PreviousBaselineCommit, -AllowQaMicrosoftSqlDownload, -SqlMediaPath. Runner kết nối chính guest VM (VMware Workstation, VMware Tools, không chạy installer trên host), chép installer vào guest, chạy từng ca từ checkpoint sạch, dùng DB synthetic và backup synthetic, xác minh phần mềm đã cài/khởi chạy/đăng nhập, loại bỏ secrets khỏi log, rồi khôi phục checkpoint ở cuối. Không chuyển external evidence file có sẵn. Runner phải thật sự chạy và tự tạo vm-smoke.json mới:
- status=Passed, actualWindowsGuest=true, checkpointRestored=true.
- commit, version, artifactSha256, previousInstallerSha256, vmId khớp chính xác candidate, file và VMware guest.
- bootstrap là boolean ghi đúng mode; nếu true, previousBaselineCommit phải khớp commit baseline đã phê duyệt.
- tests.freshFull, serverRole, standaloneRole, reboot, appOnly, upgradeFromPrevious, forcedUpgradeRollback, uninstall, databaseIntegrity, artifactIntegrityAndVersion, credentialsNotLeaked = true chỉ khi test thật. Proof ghi artifactBytes, previousInstallerBytes, installerAuthenticode đúng receipt, vmId và checkpointRestored.
- Bằng chứng từng ca/log được lưu cục bộ. Nếu bất kỳ ca nào không chạy hoặc thất bại: không tạo proof pass và trả lỗi. Không tự sửa machine config thật.

## Publish có phê duyệt riêng (chưa chạy)

Feed public được duyệt: TheGiver262/WareHousePro. Chính xác 3 assets: WarePro-Setup.exe, warepro-update.json, warepro-update.json.sig. Không công khai nếu thiếu chủ sở hữu duyệt hoặc thiếu gate.

Test logic gate không cần mạng:

~~~powershell
pwsh -NoProfile -File installer/release/Test-WareProPublishGates.ps1
~~~

Chỉ khi Minh duyệt **phát hành phiên bản cụ thể**, dùng GitHub CLI đã đăng nhập tài khoản có quyền ghi, cung cấp đúng repo, login, publisher pin và final release receipt. Chạy -WhatIf để kiểm tra local; không thực hiện GitHub writes hay upload. Windows có thể cần truy vấn xác minh chuỗi chứng thư. Khi chạy thật, script có xác nhận ShouldProcess riêng (ConfirmImpact High).

~~~powershell
& ./installer/release/Publish-WareProRelease.ps1 -ReceiptPath '<completed receipt.json>' -ExpectedGitHubLogin '<approved account>' -ConfirmRepository 'TheGiver262/WareHousePro' -ApprovePublish -WhatIf
~~~

WhatIf chỉ kiểm local, không ký/upload/công khai. Bỏ chỉ sau Minh duyệt, giữ xác nhận. Authenticode tùy chọn thêm -ExpectedPublisherThumbprint và -SignToolPath. Publisher chặn trùng tag/version, sai account/feed/commit; tạo draft đúng tested SHA, tải lại và kiểm bytes + signature cả 3 assets, mới công khai. Sau publish tải ẩn danh cả 3 assets xác minh lại và tag commit. Không overwrite/xóa/tự retry khi lỗi; đối soát publication-receipt.json. PublishedVerified chỉ khi readback public đạt.
## Lần phát hành ký đầu tiên (bootstrap có điều kiện)

Không được tạo một bản 1.2.0 public giả để đáp ứng G5. Khi feed chính thức được xác nhận public và **chưa từng có bất kỳ public release**, có thể thử upgrade từ 1.2.0 chỉ trong VM, bằng installer **unsigned QA**, bắt nguồn từ commit source 1.2.0 đã được Minh duyệt. Tạo checkout riêng immutable tại commit baseline (không dùng main đang phát triển), kiểm trạng thái sạch, không chỉnh source; build bằng script sau:

~~~powershell
pwsh -NoProfile -File installer/release/Build-WareProBootstrapBaseline.ps1 -Source '<clean checkout of approved v1.2.0 source commit>' -ExpectedCommit '<full 40 hex commit>' -IsccPath '<ISCC 6.5+>' -OutputRoot '<local QA artifacts>' -OfflineQa -NuGetSource '<approved local cache>'
~~~

Script giữ bộ lockfile dependency hash, SDK/compiler version, source commit, phiên bản, logs và digest installer BOOTSTRAP-QA. Khóa dependency graph phục vụ khả năng dựng lại, không tuyên bố hai bản nhị phân Inno build lặp lại byte-for-byte nếu compiler chèn thời gian. Chỉ dùng digest thực của artifact đã kiểm tra. Không ký/chia sẻ/phát hành artifact baseline; audit offline không đủ để chứng minh phát hành.

Sau khi duyệt commit và SHA256 baseline, thêm -FirstReleaseBootstrap, -PreviousBaselineCommit, -PreviousBaselineSha256, -PreviousBaselineReceiptPath, -PreviousInstaller cùng các VM params. Prior unsigned QA chỉ dùng cho first public release; bootstrap=true và commit/hash exact, source ancestor, locks/evidence đầy đủ. Không bỏ qua test guest. Publish từ chối bootstrap nếu bất kỳ release public nào đã tồn tại; các lần sau cần manifest+sig cũ được pin xác thực. Thiếu key/runner/guest vẫn Blocked.

### Runner G5 trên VMware

Dùng VM VMware Workstation thử nghiệm riêng với tên, đường dẫn VMX và BIOS UUID được duyệt. Guest tên `WAREPRO-QA`, tài khoản Administrator giả lập riêng, đã cài VMware Tools và có snapshot sạch `WarePro-QA-Clean-NoAutologon`; chỉ một NIC NAT đang ngắt, không chia sẻ thư mục/clipboard. Runner từ chối VM không đúng danh tính, NIC thừa và đĩa nằm ngoài thư mục VM. G5 yêu cầu `-AllowQaMicrosoftSqlDownload` để tạm kết nối NAT chỉ trong guest khi kiểm thử tải SQL chính thức của Microsoft; `-SqlMediaPath` trỏ tới bộ SQL Server 2022 Express offline có chữ ký Microsoft và SHA256 đã ghim. Sau đó ngắt NAT, khôi phục snapshot sạch kể cả khi thất bại. Không cài trên host, không dùng dữ liệu thật, không đưa media SQL hoặc thông tin đăng nhập vào repo.

Các ca Standalone, Server, Client, khởi động lại, bản cũ, rollback thật sau prepare thất bại, nâng cấp và gỡ cài đều phải có bằng chứng guest thực tế, đúng phiên bản/source commit, kiểm tra marker/DBCC và thông tin đăng nhập. Từng receipt có SHA256 trong `vm-smoke.json`; cả G5 và bước phát hành đều xác minh lại thứ tự và digest. Receipt giả lập dùng cho unit test không phải bằng chứng VM.
VMware VIX truyền tạm mật khẩu guest thử nghiệm qua tham số tiến trình. Tuyệt đối không dùng tài khoản thật. Client và Server kết nối SQL cục bộ trong guest; không tuyên bố đã kiểm thử kết nối LAN giữa hai máy.

Riêng bootstrap phát hành đầu tiên từ 1.2.0 đã duyệt: bộ cài cũ có lỗi wizard silent khi cấp tệp mật khẩu, nên không được sửa lại binary cũ. Runner yêu cầu `-HistoricalHelperDirectory`, `-HistoricalPayloadManifestPath`, `-HistoricalCompilerLogPath` của lần build baseline gốc. Kiểm tra từng hash/size của helper và compiler log gắn với receipt, dùng helper cũ tạo schema 1.2 giả lập, rồi chạy bộ cài Client 1.2 nguyên bản; helper đã cài phải khớp toàn bộ cây nguồn trước khi thử rollback/nâng cấp thật. Đây là kiểm thử lịch sử app-only, không phải Full lịch sử và không áp dụng cho release sau. SQL trả 3010 phải khởi động lại guest thật, chứng minh dịch vụ/version và đăng nhập QA tương tác. Mặc định vẫn đăng nhập thủ công.

### Tùy chọn đăng nhập một lần chỉ trên VM QA (cần duyệt rõ)

Sau khi Client khởi động lại bình thường, G5 chờ tối đa 480 giây (đồng hồ đơn điệu, chỉ đọc) để dịch vụ SQL Express tự động có sẵn chạy, xác minh phiên bản SQL Server 2022 Express thực tế, kết nối master và cơ sở dữ liệu đã tạo trước đó ở trạng thái ONLINE, có thể truy vấn. Không khởi động dịch vụ bằng tay, thay cấu hình, tạo lại hay sửa cơ sở dữ liệu; lỗi không tạm thời hoặc quá thời hạn đều chặn phát hành. Kiểm tra kết nối qua helper app-only đã cài, marker lưu trước reboot và DBCC CHECKDB vẫn bắt buộc. Receipt ghi lại từng quan sát, mốc thời gian và mã thoát của helper thật.

Nếu người vận hành không thể trực tiếp đăng nhập sau khi guest QA khởi động lại và chủ sở hữu đã duyệt rõ, tham số `-AllowDisposableQaAutologon` chỉ cho phép đăng nhập một lần bằng tài khoản Administrator giả lập trên đúng guest `WAREPRO-QA` đang offline, cô lập. Không sử dụng tài khoản thật, máy host, domain hay production. Runner mã hóa mật khẩu giả lập trong bộ nhớ bằng khóa công khai RSA-3072 OAEP-SHA256 do guest tạo; khóa riêng được bảo vệ bằng DPAPI/ACL riêng, toàn bộ tệp trao đổi bị xóa trước reboot. Winlogon dùng bí mật LSA `DefaultPassword` được bảo vệ theo tài liệu Microsoft, không dùng mật khẩu dạng plaintext trong Registry, giới hạn `AutoLogonCount=1`. Microsoft lưu ý quản trị viên guest vẫn có thể đọc bí mật LSA trong thời gian ngắn, nên bắt buộc cô lập offline và chỉ dùng thông tin giả lập. Sau khi chứng minh reboot và đăng nhập tương tác thật, runner xóa cấu hình và LSA secret trước khi chạy thêm kiểm thử/kết nối NAT, rồi kiểm tra snapshot cuối không còn secret, cấu hình hay tệp staging. Mọi lỗi chặn phát hành; code này chỉ phục vụ runner QA, không nằm trong ứng dụng hay trình cập nhật WarePro. Khi phát hành receipt đã dùng chế độ này, thêm `-ApproveQaAutologonEvidence` vào lệnh publish đã được chủ sở hữu duyệt. Tài liệu: [Microsoft bảo vệ mật khẩu đăng nhập tự động](https://learn.microsoft.com/en-us/windows/win32/secauthn/protecting-the-automatic-logon-password).
