<div align="center">

<img src="docs/branding/warepro-icon.png" width="88" height="88" alt="Logo WarePro" />

# WarePro

**Phần mềm quản lý kho hàng và bảo hành trên Windows**

Một ứng dụng mã nguồn mở dành cho quản lý sản phẩm, vận hành kho, hóa đơn, truy xuất số serial và dịch vụ hậu mãi.

[![Tiếng Việt](https://img.shields.io/badge/Ti%E1%BA%BFng_Vi%E1%BB%87t-4F46E5?style=flat-square)](README.md)
[![English](https://img.shields.io/badge/English-64748B?style=flat-square)](README.en.md)

[![MIT License](https://img.shields.io/badge/License-MIT-4F46E5?style=flat-square)](LICENSE)
[![Windows](https://img.shields.io/badge/Platform-Windows-0078D4?style=flat-square&logo=windows)](#bắt-đầu-sử-dụng)
[![.NET 10 LTS](https://img.shields.io/badge/.NET-10-512BD4?style=flat-square&logo=dotnet)](#công-nghệ)
[![SQL Server](https://img.shields.io/badge/Database-SQL%20Server-CC2927?style=flat-square)](#kiến-trúc)
[![Source v1.3.0](https://img.shields.io/badge/Source-v1.3.0-198754?style=flat-square)](#trạng-thái-dự-án)

[Khám phá giao diện](#giao-diện-phần-mềm) &nbsp;·&nbsp; [Tính năng](#tính-năng) &nbsp;·&nbsp; [Cài đặt](#bắt-đầu-sử-dụng) &nbsp;·&nbsp; [Lộ trình](#trạng-thái-dự-án) &nbsp;·&nbsp; [Bảo mật](SECURITY.md) &nbsp;·&nbsp; [Cộng đồng](#đóng-góp)

<img src="docs/screenshots/products.png" alt="Danh mục sản phẩm WarePro với bộ lọc, giá và thông tin theo dõi tồn kho" width="1040" />

<sub>Giao diện WPF thực tế · 1440 × 900 · Dữ liệu demo giả lập (ảnh từ bản v1.2.0 trước vòng QA mới)</sub>

</div>

---

> **[Tải WarePro v1.3.0](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0)** · Windows x64 · Tiếng Việt/English · MIT. Đây là bộ cài phát hành chính thức đã qua G0–G5. Bộ cài EXE chưa có Authenticode; manifest cập nhật được ký ECDSA P-256. Chỉ tải từ trang Releases của dự án.

## Tính năng

WarePro được xây dựng cho doanh nghiệp vừa và nhỏ. Các máy trạm kết nối cơ sở dữ liệu SQL Server tập trung qua mạng nội bộ đáng tin cậy, giúp đồng bộ hoạt động mua hàng, bán hàng, kho và hậu mãi.

### Kho hàng và sản phẩm

- Quản lý danh mục sản phẩm, loại hàng, thương hiệu, đơn vị tính, khách hàng và nhà cung cấp.
- Nhập/xuất kho, chuyển kho hai giai đoạn, kiểm kê, điều chỉnh và đảo giao dịch.
- Truy xuất số serial, vị trí kho và lịch sử biến động tồn kho.

### Kinh doanh và bảo hành

- Hóa đơn mua/bán, theo dõi thanh toán và chứng từ kho liên quan.
- Quyền bảo hành, tiếp nhận yêu cầu, chuyển hãng xử lý, đổi sản phẩm hoặc kết thúc bảo hành.
- Dashboard kinh doanh, báo cáo tồn kho, in chứng từ và nhập/xuất Excel/CSV.

### Quản trị và bảo trì

- Phân quyền theo vai trò, phân công kho và nhật ký thay đổi.
- Ghi dữ liệu theo giao dịch, nâng cấp cấu trúc cơ sở dữ liệu, sao lưu và hoàn tác nâng cấp.
- Bắt buộc đổi mật khẩu tạm thời; kiểm tra và tải bản cập nhật đã xác minh trong nền theo lựa chọn của người dùng. Cài đặt vẫn cần quản trị viên xác nhận.

### Ngôn ngữ và cập nhật

- Chọn **VI · Tiếng Việt** hoặc **EN · English** tại màn hình đăng nhập hoặc thanh trên cùng của cửa sổ chính. Giao diện đổi ngôn ngữ trực tiếp và ghi nhớ lựa chọn theo tài khoản Windows hiện tại. Tiếng Việt là mặc định khi chưa chọn; dữ liệu nghiệp vụ, mã sản phẩm/chứng từ và dữ liệu nhập không bị dịch.
- Mở **Hệ thống > Cập nhật WarePro** để kiểm tra thủ công, hoặc bật **Tự động kiểm tra và tải bản cập nhật** (mặc định tắt). Khi bật và có internet, ứng dụng tự kiểm tra định kỳ và có thể tải bộ cài hợp lệ đã được xác minh trong nền.
- Tự động kiểm tra/tải **không phải tự động cài đặt**. Chỉ quản trị viên có thẩm quyền mới có thể chủ động xác nhận mở trình cài. Lưu công việc, đóng các phiên WarePro theo hướng dẫn và chọn thời điểm bảo trì trước khi nâng cấp. Ứng dụng không tự đóng hoặc tự nâng cấp cơ sở dữ liệu.
- Kênh cập nhật chính thức là [GitHub Releases](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0). WarePro xác minh chữ ký ECDSA P-256 của manifest bằng khóa công khai ghim sẵn, phiên bản, kích thước và SHA-256 của bộ cài. Bộ cài EXE chưa có Authenticode nên Windows có thể cảnh báo nhà phát hành chưa xác minh. Không bỏ qua chính sách bảo mật của Windows.

## Giao diện phần mềm

Các ảnh dưới đây được kết xuất từ giao diện WPF thực tế với dữ liệu demo đã được làm sạch trên SQL Server thử nghiệm độc lập. Không chứa thông tin khách hàng hay doanh nghiệp thật.

### 01 · Dashboard kinh doanh

Theo dõi giá trị hóa đơn bán/mua (gồm thuế), công nợ và sản phẩm bán chạy; chênh lệch hóa đơn không phải lợi nhuận kế toán.

<img src="docs/screenshots/dashboard.png" alt="Dashboard kinh doanh với biểu đồ giá trị hóa đơn và tổng hợp công nợ" width="1040" />

**Vận hành và kho hàng:** xem xu hướng nhập/xuất, tổng yêu cầu bảo hành và hoạt động gần đây.

<img src="docs/screenshots/dashboard-operations.png" alt="Dashboard vận hành và kho hàng" width="1040" />

### 02 · Báo cáo tồn kho

Tìm kiếm theo sản phẩm, danh mục hoặc trạng thái tồn kho; theo dõi số lượng và xuất báo cáo.

<img src="docs/screenshots/inventory.png" alt="Báo cáo tồn kho với dữ liệu sản phẩm và số dư ban đầu giả lập" width="1040" />

### 03 · Quản lý Serial / IMEI

Theo dõi từng số serial theo sản phẩm, thương hiệu và trạng thái; tra cứu chi tiết hoặc xuất Excel.

<img src="docs/screenshots/serial-tracking.png" alt="Quản lý serial và IMEI với trạng thái từng sản phẩm demo" width="1040" />

### 04 · Hóa đơn mua hàng

Quản lý hóa đơn nhà cung cấp, trạng thái thanh toán, tiền thuế và tổng tiền; có thể tạo từ phiếu nhập.

<img src="docs/screenshots/purchases.png" alt="Hóa đơn nhập hàng với bộ lọc và tình trạng thanh toán" width="1040" />

### 05 · Hóa đơn bán hàng

Quản lý chứng từ bán hàng, giá trị, trạng thái hóa đơn, lịch sử thanh toán và in chứng từ.

<img src="docs/screenshots/sales.png" alt="Danh sách hóa đơn bán hàng và trạng thái thanh toán" width="1040" />

### 06 · Quyền bảo hành

Tra cứu quyền bảo hành theo Serial/IMEI, sản phẩm hoặc khách hàng; theo dõi ngày bắt đầu, hết hạn và hiệu lực.

<img src="docs/screenshots/warranty-coverage.png" alt="Danh sách quyền bảo hành với thời hạn và trạng thái hiệu lực" width="1040" />

### 07 · Yêu cầu bảo hành

Tìm phiếu theo số serial, khách hàng và trạng thái; theo dõi từ tiếp nhận đến khi xử lý xong.

<img src="docs/screenshots/warranty.png" alt="Quản lý yêu cầu bảo hành với dữ liệu demo" width="1040" />

<sub>Giới hạn dữ liệu demo: trình nhập hiện chưa ghi số dư đầu kỳ hoặc tái tạo sổ kho nên số tồn ban đầu là 0. Một số trạng thái bảo hành lịch sử còn cần chuẩn hóa.</sub>

---

## Trạng thái dự án

Bản v1.3.0 đã qua quy trình G0–G5, bao gồm kiểm tra mã nguồn và dependency, build/test, SQL Server, giao diện WPF Anh–Việt, đóng gói Inno Setup và kiểm thử thực tế trên máy ảo Windows sạch. Đây là bằng chứng nghiệm thu gói phát hành, **không phải chứng nhận vận hành sản xuất**. Trước khi dùng dữ liệu thật, hãy nghiệm thu môi trường và sao lưu dữ liệu.

| Trạng thái | Phạm vi |
| --- | --- |
| Đã triển khai | Sản phẩm, kho hàng, hóa đơn, bảo hành, nhập dữ liệu, báo cáo, tài khoản và nhật ký |
| Đã triển khai | Kiến trúc SQL Server nhiều máy trạm, bảo vệ giao dịch và đồng thời, nâng cấp dữ liệu, bắt buộc đổi mật khẩu tạm |
| Đã triển khai và kiểm thử | Chuyển ngữ Anh–Việt trực tiếp, bộ cài song ngữ; kiểm tra/tải cập nhật tùy chọn trong nền, cài sau khi quản trị viên xác nhận |
| Đã nghiệm thu G5 | Cài độc lập, máy chủ dữ liệu, máy trạm, khởi động lại, gỡ cài đặt và nâng cấp từ bản lịch sử 1.2.0 trên môi trường QA độc lập |
| Đã nghiệm thu gói phát hành | Nâng cấp lỗi có chủ đích sau khi chuẩn bị DB, hoàn tác tệp chương trình và cơ sở dữ liệu về bản trước; gói cập nhật được kiểm tra chữ ký manifest ECDSA P-256 và SHA-256. EXE chưa có Authenticode |
| Cần kiểm thử thêm | Vận hành LAN dài hạn, tải đồng thời lớn, tương thích thiết bị ngoại vi và rà soát bảo mật độc lập |
| Giới hạn dữ liệu demo | Chưa nhập đầy đủ số dư và sổ kho từ workbook; cần đối soát trạng thái bảo hành và một số tổng hóa đơn mẫu |
| Cần hoàn thiện | In nhiều trang (hiện từ chối in thiếu nội dung), phạm vi phân quyền theo kho, diễn tập gián đoạn nâng cấp ngoài tình huống khóa tệp đã thử |
| Chưa có | Web/mobile, dịch vụ cloud đa doanh nghiệp và đồng bộ offline |

### Lộ trình đề xuất

- [x] Kiểm thử bộ cài và gỡ cài đặt trên môi trường Windows sạch.
- [x] Kiểm thử ba chế độ cài đặt và nâng cấp từ các phiên bản trước được hỗ trợ.
- [x] Phát hành bộ cài kèm manifest ký ECDSA P-256, xác minh checksum và kênh cập nhật chính thức; thông báo rõ nếu bộ cài chưa có Authenticode.
- [ ] Mở rộng kiểm thử giao diện tương tác và nhiều máy trạm; ghi lại các tình huống hỗ trợ.
- [ ] Cải thiện dữ liệu demo qua quy trình ghi số dư đầu kỳ/sổ kho hợp lệ và chuẩn hóa trạng thái bảo hành cũ.
- [ ] Nghiệm thu giao diện Anh–Việt trên các môi trường người dùng thực tế; kiểm thử thêm cập nhật từ những bản phát hành tương lai.

Các mốc chưa đánh dấu là kế hoạch cải tiến, không phải cam kết thời hạn. Xem [v1.3.0](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0) để tải bộ cài.

## Kiến trúc

WarePro là ứng dụng desktop, không phải dịch vụ web công khai. Mỗi máy trạm Windows chạy WPF và kết nối cùng một cơ sở dữ liệu SQL Server qua LAN đáng tin cậy.

| Tầng | Trách nhiệm |
| --- | --- |
| WPF / XAML | Giao diện, binding dữ liệu và tương tác |
| ViewModel (MVVM) | Trạng thái giao diện, lệnh và điều hướng |
| Domain và service | Ghi sổ kho, bảo hành, hóa đơn, phân quyền và quy tắc nghiệp vụ |
| EF Core / SQL Server | Giao dịch, khóa ngoại, ràng buộc duy nhất, kiểm soát đồng thời row-version và lưu dữ liệu |
| Setup và core dùng chung | Cấu hình, thông tin xác thực, migration và hỗ trợ triển khai |

Ứng dụng bảo vệ tính nhất quán tồn kho qua giao dịch ghi sổ, khóa và kiểm soát đồng thời lạc quan. Giao dịch xung đột phải tải lại và thử lại thay vì ghi đè âm thầm. Xem [Kiểm soát đồng thời cơ sở dữ liệu](docs/DATABASE_CONCURRENCY.md).

## Công nghệ

- C# / .NET 10 LTS, Windows Presentation Foundation (WPF), XAML, CommunityToolkit.Mvvm
- Entity Framework Core 10, Microsoft.Data.SqlClient và SQL Server
- Material Design UI, LiveChartsCore, ClosedXML, CsvHelper và BCrypt.Net
- xUnit, Moq, kiểm thử SQLite in-memory và tích hợp SQL Server
- Inno Setup để đóng gói Windows

## Bắt đầu sử dụng

### Tải và cài đặt bản phát hành

- Tải `WarePro-Setup.exe` tại [v1.3.0](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0). Bản cài tự chứa runtime .NET; không cần SDK để sử dụng.
- Trang phát hành còn có `warepro-update.json` và `warepro-update.json.sig` để trình cập nhật xác minh bằng khóa ghim sẵn. Xem [hướng dẫn cài đặt](docs/user-guides/windows-installation.vi.md); không dùng dữ liệu thật khi chưa nghiệm thu cấu hình và sao lưu.
- EXE chưa có Authenticode. Không nhầm chữ ký manifest của dự án với chứng chỉ ký mã được Windows tin cậy.

### Yêu cầu

- Windows x64 còn được Microsoft và .NET 10 hỗ trợ, ưu tiên Windows 11. Windows 10 chỉ hỗ trợ các bản LTSC/Enterprise còn vòng đời theo [danh sách Microsoft](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md); Windows 10 Pro không phải môi trường triển khai khách hàng được hỗ trợ. Môi trường phát triển cần .NET SDK 10.0.405 theo `global.json` (runtime 10.0.16), hỗ trợ WPF. Windows Server 2022 Desktop Experience dùng cho kiểm thử bộ cài khi cần.
- Một bản SQL Server được hỗ trợ, ví dụ SQL Server Express 2022.
- Inno Setup 6 và môi trường Windows thử nghiệm có quyền quản trị nếu cần build và kiểm tra bộ cài.

Clone kho mã nguồn và build solution:

~~~powershell
git clone https://github.com/TheGiver262/WareHousePro.git
cd WareHousePro
dotnet restore WarePro.sln
dotnet build WarePro.sln -c Release --no-restore
~~~

Có thể mở **WarePro.sln** trong Visual Studio nếu muốn sử dụng IDE.

### Thiết lập cơ sở dữ liệu phát triển

Sử dụng **cơ sở dữ liệu thử nghiệm mới và độc lập**, tuyệt đối không dùng dữ liệu doanh nghiệp đang vận hành. Build và chạy bộ cài được hỗ trợ trong môi trường thử nghiệm để khởi tạo schema 12 và mật khẩu quản trị viên do người cài chọn. Chỉ chọn Demo khi cần dữ liệu mẫu giả lập. Các máy trạm kết nối máy chủ dùng chung, không tự tạo cơ sở dữ liệu riêng.

Không chạy tập lệnh lịch sử [database_schema.sql](Database/database_schema.sql) để cài mới. Tệp này chỉ là tài liệu tham chiếu; quy trình setup sử dụng migration dùng chung. Với dữ liệu được khởi tạo từ bản mã nguồn cũ, chạy quy trình bảo trì/nâng cấp được hỗ trợ trước khi mở bản ứng dụng mới: chạy lại schema 12 bổ sung cột kiểm kê serial và cập nhật ràng buộc mục đích chứng từ. Luôn sao lưu trước; không chỉ chép đè EXE.

Sau khi khởi tạo, chạy dự án desktop với kết nối đã cấu hình:

~~~powershell
dotnet run --project WarePro.Desktop/WarePro.Desktop.csproj
~~~

Với SQL Server phát triển độc lập đã được khởi tạo, có thể dùng biến môi trường để ghi đè cấu hình kết nối:

~~~powershell
$env:WAREPRO_CONNECTION_STRING = 'Server=.\SQLEXPRESS;Database=WareProDev;Trusted_Connection=True;Encrypt=True;TrustServerCertificate=True'
dotnet run --project WarePro.Desktop/WarePro.Desktop.csproj
~~~

Khi triển khai qua mạng, sử dụng chứng chỉ SQL Server hợp lệ đáng tin cậy và `TrustServerCertificate=False`. Không đưa thông tin đăng nhập vào mã nguồn hoặc log.

### Build bộ cài nội bộ

Các lệnh sau tạo bộ cài phát triển, **không** tạo bản phát hành chính thức đã được nghiệm thu và ký manifest.

~~~powershell
$build = Join-Path (Get-Location) ('artifacts/local-' + [guid]::NewGuid().ToString('N'))
$app = Join-Path $build 'app'; $helper = Join-Path $build 'helper'; $manifest = Join-Path $build 'warepro-payload.json'
$version = '1.3.0'
dotnet publish WarePro.Desktop/WarePro.Desktop.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $app
if ($LASTEXITCODE) { throw 'Desktop publish failed' }
dotnet publish WarePro.SetupHelper/WarePro.SetupHelper.csproj -c Release -r win-x64 --self-contained true -p:DebugType=None -p:DebugSymbols=false -o $helper
if ($LASTEXITCODE) { throw 'SetupHelper publish failed' }
& ./installer/release/New-WareProPayloadManifest.ps1 -AppDirectory $app -HelperDirectory $helper -AppVersion $version -OutputFile $manifest
ISCC.exe "/DMyAppVersion=$version" "/DPublishDir=$app" "/DSetupHelperDir=$helper" "/DPayloadManifest=$manifest" "/O$build" installer/WarePro.iss
if ($LASTEXITCODE) { throw 'Installer compile failed' }
~~~

Xem [Hướng dẫn cài đặt Windows](docs/user-guides/windows-installation.vi.md) để biết các vai trò cài đặt được hỗ trợ. Không bỏ qua kiểm tra chữ ký trong trình cập nhật. Dành cho người bảo trì: [quy trình kiểm thử và chuẩn bị phát hành thủ công G0–G5](installer/release/README.vi.md). Pipeline không tự phát hành sản phẩm; chỉ phát hành sau khi đầy đủ chữ ký, kiểm thử VM và phê duyệt.

## Cấu trúc mã nguồn

~~~text
WareHousePro/
├── WarePro.sln                 # Solution Visual Studio
├── WarePro.Desktop/             # WPF: giao diện, ViewModel, service nghiệp vụ
├── WarePro.Desktop.Tests/       # Unit test, hợp đồng mã UI, hồi quy
├── WarePro.Core/                # Cấu hình và migration dùng chung
├── WarePro.SetupHelper/         # Cài đặt, khởi tạo, bảo trì
├── WarePro.SqlServer.Tests/     # Kiểm thử schema và tích hợp SQL Server
├── WarePro.SetupHelper.SqlRegressionTests/ # Kiểm thử vòng đời nâng cấp
├── Database/                   # Schema lịch sử và dữ liệu Excel demo
├── installer/                  # Inno Setup và kiểm thử sơ bộ bộ cài
└── docs/                       # Tài liệu kỹ thuật công khai
~~~

Namespace C# bên trong được giữ tương thích với ứng dụng hiện tại; tên thư mục và dự án sử dụng tiếng Anh.

## Kiểm thử và xác minh

~~~powershell
dotnet test WarePro.sln -c Release --no-build --no-restore
~~~

Nghiệm thu v1.3.0: G0–G5 đạt; bao gồm test tự động, SQL Server thử nghiệm có thể hủy, kiểm thử 24 màn hình WPF Anh–Việt ở bốn kích thước, kiểm tra tính toàn vẹn bộ cài và kịch bản thực tế trên VM Windows sạch. Kiểm thử nâng cấp có khóa tệp thực đã xác minh hoàn tác DB, tệp chương trình, thông tin gỡ cài đặt, cấu hình và đăng nhập bản cũ trước khi nâng cấp lại thành công. Chưa bao hàm thử tải LAN dài hạn, mọi máy in hoặc mọi thiết bị ngoại vi, chứng nhận WCAG hay rà soát bảo mật độc lập. Xem [quy trình G0–G5](installer/release/README.vi.md) và [bộ test SQL](WarePro.SetupHelper.SqlRegressionTests/README.md). Không trỏ test vào dữ liệu doanh nghiệp.

## Bảo mật và dữ liệu

WarePro dùng BCrypt để băm mật khẩu, bắt buộc đổi mật khẩu tạm trước khi vào ứng dụng, phân quyền tại tầng service, nhật ký kiểm toán và xác minh chữ ký bản cập nhật. Ứng dụng giả định môi trường cục bộ hoặc LAN đáng tin cậy. Phân quyền ứng dụng không bảo vệ trước người có thông tin đăng nhập trực tiếp cơ sở dữ liệu hoặc kiểm soát client đã sửa đổi.

Giới hạn SQL cho máy trạm đáng tin cậy, cấp quyền tối thiểu, duy trì sao lưu và không công khai SQL Server ra internet. Xem [SECURITY.md](SECURITY.md). Tệp Excel kèm theo chỉ chứa dữ liệu demo giả lập, không phải tài khoản và thông tin khách hàng thật.

## Đóng góp

Chào mừng các báo cáo lỗi và đóng góp bằng tiếng Việt hoặc tiếng Anh. Dùng dữ liệu giả lập, không đăng bản sao lưu, dữ liệu khách hàng, mật khẩu hoặc chi tiết khai thác trong issue.

- [Hướng dẫn đóng góp](CONTRIBUTING.md)
- [Quy tắc ứng xử](CODE_OF_CONDUCT.md)
- [Chính sách bảo mật và báo cáo riêng tư](SECURITY.md)
- [Khả năng tiếp cận](ACCESSIBILITY.md)
- [Báo lỗi hoặc đề xuất](https://github.com/TheGiver262/WareHousePro/issues/new/choose)

## Giấy phép

Mã nguồn gốc WarePro được phát hành theo [giấy phép MIT](LICENSE). Xem [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) để biết giấy phép thư viện phụ thuộc. Microsoft SQL Server và công cụ cài đặt có điều khoản riêng.
