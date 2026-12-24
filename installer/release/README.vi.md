# WarePro – phát hành thủ công trên Windows

Pipeline local không dùng GitHub Actions; workflow GitHub chỉ còn nút chạy thủ công dự phòng. Script này **không bao giờ tạo tag, push Git, tạo release GitHub, tải package lên hoặc cài phần mềm trên máy đang làm việc**. Không cung cấp mật khẩu thật hay connection string thật cho các test.

## Cách chạy

Cần PowerShell 7, Git, .NET SDK hỗ trợ net8.0-windows, Docker Desktop chạy Linux containers. Chạy từ checkout sạch:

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
| G2 | SQL Server 2022 ephemeral: schema/upgrade, SetupHelper, desktop real SQL, quota tối thiểu 25/9/10; toàn bộ TRX phải pass không skip | fail stop; thiếu image/tool đánh dấu blocked |
| G3 | business cycle SQL: purchase→transfer→sale→payment→warranty/repair/replacement và kiểm kê âm/dương cùng ca âm tính; smoke runner WPF thực tế xác nhận commit, version và đổi ngôn ngữ | thiếu runner hoặc evidence không khẳng định được thì blocked, không xem SQL test là GUI test |
| G4 | build hai payload self-contained win-x64, kiểm version/hash và đọc trực tiếp metadata pin từ WarePro.dll, Inno Setup **6.5+**; nếu compiler chưa có, giữ receipt payload nhưng đánh dấu Blocked. QA package mang hậu tố QA, không đủ điều kiện phát hành. ReleasePrep ký pin chính thức, SHA256 và timestamp RFC3161 | không tự cài Inno Setup/signing tool, không tạo chứng thư giả |
| G5 | kiểm chữ ký độc lập, hash, sau đó thử installer đầy đủ trên Windows VM tách biệt | fail-closed khi không có VM đã được duyệt và evidence install/upgrade/rollback. Không chạy installer trên máy developer. |

G3 runner contract (script nội bộ được review cùng mã nguồn): installer/release/Invoke-WareProWpfSmoke.ps1 -OutputDirectory <run> -Commit <sha> -Version <version> chạy bằng host Windows, dùng **chỉ** SQL QA master truyền trong env; desktop profile/settings và dữ liệu giả riêng; tạo wpf-smoke.json với status=Passed, commit, version, actualWpf=true, languageSwitchVerified=true. Nếu runner chưa có, G3 dừng. Không cho bên ngoài cung cấp file evidence thay cho runner thực thi.

G5 hiện không tự động cài VM: cần chuẩn bị riêng Hyper-V/VM disposable và credential qua kênh an toàn, snapshot trước thử. Dùng installer/tests/Invoke-WareProInstallerSmoke.ps1 **chỉ từ trong VM**, sau khi được phép thử. Dùng tên DB QA duy nhất; không dùng máy chủ/dữ liệu/cấu hình thật. Chạy Full (SQL Express), AppOnly, upgrade từ bản cũ đã xác thực, uninstall; sau đó buộc một lỗi nâng cấp có kiểm soát để xác nhận rollback khôi phục dữ liệu, cấu hình và trạng thái truy cập. Kiểm hashes/version, database integrity và tải lại snapshot. SetupHelper tests ở G2 hỗ trợ nhưng không chứng minh installer thực trong Windows VM. G5 có giao diện runner đã định nghĩa, nhưng sẽ báo Blocked cho đến khi runner thực được review, commit và có VM đủ điều kiện. Không cho phép nhập JSON đã có thay cho thi hành runner.

ReleasePrep mẫu, **không publish**:

~~~powershell
pwsh -NoProfile -File installer/release/Invoke-WareProRelease.ps1 -Mode ReleasePrep -Through G5 -PublisherThumbprint '<40 hex pin đã duyệt>' -TimestampUrl '<HTTPS RFC3161 service>' -IsccPath '<ISCC.exe 6.5+>' -SignToolPath '<signtool.exe>' -ReleaseNotesFile '<approved notes file>'
~~~

Lockfiles chưa có ở baseline. Trước release tạo/đánh giá/commit toàn bộ packages.lock.json với RuntimeIdentifiers=win-x64 thống nhất cho restore/test/publish; chạy lại từ clean checkout. Tạo lockfile bằng cache offline vẫn chưa chứng minh NuGet audit; ReleasePrep bắt buộc restore audit thật với lockfile và không dùng OfflineQa; audit source nuget.org, NU1900/NU1905 (không thể audit) và NU1903/NU1904 (lỗ hổng high/critical) đều chặn phát hành. Chứng thư chính thức phải có private key trong Windows certificate store (không chép PFX hoặc password vào repo). Đối chiếu thumbprint với pin phiên bản đã phân phối để không làm đứt updater. **Không đổi pin tùy tiện**. Script ký SDK bằng đúng thumbprint cung cấp và test lại WinTrust. G4 tạo manifest-draft.json với dữ liệu SHA256/size/version và notes; chứa trạng thái draft, publishedAtUtc chưa gán, cố ý không là manifest updater hợp lệ.

Sau toàn bộ gate pass và Minh duyệt phát hành, mới thực hiện thao tác phát hành riêng: dùng version/commit duyệt, kiểm lại digest/chữ ký, tạo manifest đúng schema installer/update-manifest.schema.json (bỏ trạng thái draft và đặt publishedAtUtc đúng thời điểm), tải đúng WarePro-Setup.exe và manifest, xác nhận trang release và kiểm thử update với bản trước. Không được gọi đây là “đã phát hành” trước khi tải và xác minh thật. Preflight không gọi publish. Dùng script Publish-WareProRelease.ps1 riêng sau phê duyệt của Minh như mô tả bên dưới.

## Biên nhận và lưu giữ

Mỗi run thư mục riêng artifacts/manual-release/<timestamp>-<id>/receipt.json: stage Passed/Failed/Blocked/NotRun, thời gian, bằng chứng log/TRX + SHA256, version, commit, checksum công cụ, package digest, tình trạng cleanup SQL. Receipt complete=false nếu chỉ chạy một phần; published=false luôn đúng với script. Không suy diễn pass của bước chưa chạy. Log QA không đưa lên public repo; không gửi credential, seed thực, hoặc database backup. Log được lọc password ngẫu nhiên của container trước khi ghi nhận hash. Review lỗi cần dựa trên log local, không copy nguyên log có dữ liệu không cần thiết.

## G5 Windows VM – hợp đồng runner triển khai tiếp

Cần Hyper-V có guest Windows chạy được, tên WarePro-QA-* do chủ sở hữu dành riêng, checkpoint WarePro-QA-Clean và xác nhận rõ -ConfirmDisposableVm. Không dùng guest sản xuất. Truyền PSCredential trong process, không nhập mật khẩu qua CLI hoặc lưu vào biên nhận. Bình thường cần bản trước đã ký thật, cùng publisher pin chính thức; G5 xác minh chữ ký và hash. Riêng phát hành đầu tiên có chế độ bootstrap bên dưới, không giả vờ đã có bản phát hành cũ. Các tham số bổ sung của ReleasePrep:

~~~powershell
$credential=Get-Credential
pwsh -NoProfile # Khởi động PowerShell 7 trước nếu cần, không truyền credential qua command-line
# Trong phiên PowerShell 7, gọi script trực tiếp:
& ./installer/release/Invoke-WareProRelease.ps1 -Mode ReleasePrep -Through G5 -VmName 'WarePro-QA-Test' -VmCredential $credential -PreviousSignedInstaller '<previous trusted .exe>' -ConfirmDisposableVm -PublisherThumbprint '<pin>' -TimestampUrl '<service>' -IsccPath '<path>' -SignToolPath '<path>' -ReleaseNotesFile '<notes>'
~~~

Runner bắt buộc có mã nguồn được review và track tại installer/release/Invoke-WareProVmSmoke.ps1, nhận -VmName, -VmCredential, -InstallerPath, -PreviousInstallerPath, -OutputDirectory, -Commit, -Version, -ConfirmDisposableVm, -FirstReleaseBootstrap:<bool>, -PreviousBaselineCommit. Runner kết nối chính guest VM (ví dụ PowerShell Direct, không chạy installer trên host), chép installer vào guest, chạy từng ca từ checkpoint sạch, dùng DB synthetic và backup synthetic, xác minh phần mềm đã cài/khởi chạy/đăng nhập, loại bỏ secrets khỏi log, rồi khôi phục checkpoint ở cuối. Không chuyển external evidence file có sẵn. Runner phải thật sự chạy và tự tạo vm-smoke.json mới:
- status=Passed, actualWindowsGuest=true, checkpointRestored=true.
- commit, version, artifactSha256, previousInstallerSha256, vmId khớp chính xác candidate, file và Hyper-V guest.
- bootstrap là boolean ghi đúng mode; nếu true, previousBaselineCommit phải khớp commit baseline đã phê duyệt.
- tests.freshFull, appOnly, upgradeFromPrevious, forcedUpgradeRollback, uninstall, databaseIntegrity, signatureAndVersion, credentialsNotLeaked đều là boolean true **chỉ sau phép thử tương ứng**.
- Bằng chứng từng ca/log được lưu cục bộ. Nếu bất kỳ ca nào không chạy hoặc thất bại: không tạo proof pass và trả lỗi. Không tự sửa machine config thật.

## Publish có phê duyệt riêng (chưa chạy)

Feed mặc định đã khai báo trong WarePro là **TheGiver262/WarePro-Releases**, repo phát hành riêng, asset chính xác WarePro-Setup.exe và warepro-update.json. Kiểm tra public gần nhất trả 404. Cần chủ sở hữu xác nhận và cấp quyền repo chính thức/public, không tự tạo feed mới hoặc trỏ sang source repo. Cần ký chính thức, pin đúng, NuGet lockfiles (6 file đã tạo và kiểm tra restore locked bằng cache offline; chưa audit online), artifact và toàn bộ G0–G5 đạt trước khi publish.

Test logic gate không cần mạng:

~~~powershell
pwsh -NoProfile -File installer/release/Test-WareProPublishGates.ps1
~~~

Chỉ khi Minh duyệt **phát hành phiên bản cụ thể**, dùng GitHub CLI đã đăng nhập tài khoản có quyền ghi, cung cấp đúng repo, login, publisher pin và final release receipt. Chạy -WhatIf để kiểm tra local; không thực hiện GitHub writes hay upload. Windows có thể cần truy vấn xác minh chuỗi chứng thư. Khi chạy thật, script có xác nhận ShouldProcess riêng (ConfirmImpact High).

~~~powershell
& ./installer/release/Publish-WareProRelease.ps1 -ReceiptPath '<release-prep receipt.json>' -ExpectedPublisherThumbprint '<official 40 hex pin>' -ExpectedGitHubLogin '<approved account>' -ConfirmRepository 'TheGiver262/WarePro-Releases' -SignToolPath '<signtool.exe>' -ApprovePublish -WhatIf
~~~

Bỏ -WhatIf chỉ sau phê duyệt, không thêm -Confirm:$false để lách xác nhận. Script xác minh lại signed artifact, đúng digest/size/version/pin/source commit, toàn bộ gates + hashes/TRX, VM proof, metadata pin của app; kiểm tra GitHub account, repo public đã duyệt, quyền ghi, version mới hơn stable đang có, tag không tồn tại. Sau đó tạo **draft**, tải lại cả 2 assets qua gh để đối chiếu hash, rồi mới chuyển draft thành stable latest. Gắn source commit và installer SHA256 trong release notes vì tag trên repo phát hành riêng không phải commit source. Không viết đè release/tag có sẵn. Nếu lỗi giữa chừng, giữ draft/biên nhận publication-receipt.json và yêu cầu đối soát thủ công; không tự xóa hay tự retry. PublishedVerified chỉ khi đọc lại release và latest đúng tag. Không gọi bước này từ preflight.
## Lần phát hành ký đầu tiên (bootstrap có điều kiện)

Không được tạo một bản 1.2.0 public giả để đáp ứng G5. Khi feed chính thức được xác nhận public và **chưa từng có bất kỳ public release**, có thể thử upgrade từ 1.2.0 chỉ trong VM, bằng installer **unsigned QA**, bắt nguồn từ commit source 1.2.0 đã được Minh duyệt. Tạo checkout riêng immutable tại commit baseline (không dùng main đang phát triển), kiểm trạng thái sạch, không chỉnh source; build bằng script sau:

~~~powershell
pwsh -NoProfile -File installer/release/Build-WareProBootstrapBaseline.ps1 -Source '<clean checkout of approved v1.2.0 source commit>' -ExpectedCommit '<full 40 hex commit>' -IsccPath '<ISCC 6.5+>' -OutputRoot '<local QA artifacts>' -OfflineQa -NuGetSource '<approved local cache>'
~~~

Script giữ bộ lockfile dependency hash, SDK/compiler version, source commit, phiên bản, logs và digest installer BOOTSTRAP-QA. Khóa dependency graph phục vụ khả năng dựng lại, không tuyên bố hai bản nhị phân Inno build lặp lại byte-for-byte nếu compiler chèn thời gian. Chỉ dùng digest thực của artifact đã kiểm tra. Không ký/chia sẻ/phát hành artifact baseline; audit offline không đủ để chứng minh phát hành.

Sau khi có phê duyệt commit và SHA256 baseline cụ thể, thêm các tham số G5: -FirstReleaseBootstrap, -PreviousBaselineCommit '<full commit>', -PreviousBaselineSha256 '<approved installer hash>', -PreviousBaselineReceiptPath '<bootstrap-baseline-receipt.json>', -PreviousInstaller '<WarePro-Setup-BOOTSTRAP-QA-1.2.0.exe>'. Các điều kiện G5 khác vẫn đầy đủ, không bỏ qua VM: bản 1.3.0 ký chính thức, VM thực, clean install, app-only, upgrade từ 1.2.0 unsigned QA, ép lỗi upgrade rồi rollback kiểm dữ liệu, uninstall và restore checkpoint. Commit baseline phải là ancestor của source release; receipt, dependency snapshots và artifact hash/size/version phải khớp. vm-smoke.json phải ghi rõ bootstrap=true, previousBaselineCommit đúng. Publish đọc toàn bộ trang release feed và từ chối bootstrap nếu **bất kỳ release public nào** tồn tại, ngay cả prerelease. Nếu feed 404, cert hoặc VM runner thiếu, vẫn Blocked. Sau lần phát hành ký đầu tiên, các bản sau dùng installer public trước đó đã ký cùng publisher và không dùng bootstrap.