# WarePro

WarePro là ứng dụng quản lý kho, hàng hóa và bảo hành dành cho Windows. Phần mềm chạy trên các máy client; dữ liệu dùng chung được lưu trong SQL Server trung tâm và truy cập qua mạng LAN.

## Tính năng chính

- quản lý sản phẩm, đơn vị tính, thương hiệu, danh mục, khách hàng và nhà cung cấp;
- nhập kho, xuất kho, chuyển kho, kiểm kê và điều chỉnh tồn kho;
- quản lý serial, truy vết lịch sử hàng hóa và số lượng tồn;
- lập hóa đơn mua, hóa đơn bán và theo dõi thanh toán;
- tiếp nhận, xử lý và đổi sản phẩm bảo hành;
- nhập dữ liệu từ Excel/CSV, in chứng từ và xuất báo cáo;
- quản lý tài khoản, phân quyền theo vai trò và lưu nhật ký thao tác;
- kiểm tra, tải và xác minh bản cập nhật phần mềm.

## Kiến trúc

WarePro dùng mô hình desktop client–server:

1. mỗi máy client cài ứng dụng WarePro;
2. ứng dụng kết nối qua LAN tới một SQL Server trung tâm;
3. mọi client đọc và ghi trên cùng cơ sở dữ liệu;
4. SQL Server quản lý transaction, khóa, ràng buộc và tính nhất quán dữ liệu.

Trong ứng dụng, mã nguồn được tổ chức theo MVVM:

```text
WPF Views
    ↓ binding/command
ViewModels
    ↓ gọi nghiệp vụ
Services + Inventory domain
    ↓ Entity Framework Core
SQL Server trung tâm
```

## Công nghệ

- C# và .NET 8;
- WPF/XAML;
- MVVM với CommunityToolkit.Mvvm;
- Entity Framework Core 8;
- SQL Server và Microsoft.Data.SqlClient;
- Material Design cho giao diện;
- ClosedXML và CsvHelper cho Excel/CSV;
- LiveChartsCore cho biểu đồ;
- BCrypt.Net cho mật khẩu;
- xUnit, Moq và SQLite in-memory cho kiểm thử;
- Inno Setup cho bộ cài Windows.

## Hiệu năng truy vấn

Các luồng ghi kho và import tải dữ liệu tham chiếu theo lô trước khi xử lý dòng: nhập kho, xuất kho, chuyển kho, đảo chứng từ và Dynamic Import. Việc này tránh số truy vấn `SELECT` tăng theo số dòng hoặc serial.

Query-count tests dùng `DbCommandInterceptor` và so sánh lô nhỏ với lô lớn. Chúng bao phủ ghi sổ kho, chuyển kho, đảo chứng từ, import danh mục/sản phẩm/serial, chứng từ nhập/xuất và hóa đơn, gồm cả replay hóa đơn.

Kiểm tra đầy đủ:

```powershell
dotnet test QuanLyHangHoa/QuanLyHangHoa.sln --no-restore -m:1 -nr:false -p:UseSharedCompilation=false -p:RestoreBuildInParallel=false
dotnet build QuanLyHangHoa/QuanLyHangHoa.sln --no-restore -m:1 -nr:false -p:UseSharedCompilation=false -p:RestoreBuildInParallel=false
```

Mốc xác minh lịch sử 03/08/2026: 904 test pass, 0 fail; 15 test tích hợp SQL Server/real database được skip theo cấu hình sẵn có. Build đạt 0 warning và 0 error.

## Chạy từ source

WarePro cần Windows 10/11 (x64), .NET 8 Desktop Runtime/SDK hoặc SDK mới hơn có thể build net8.0-windows, và SQL Server Express/SQL Server được hỗ trợ.

1. Dùng database **riêng để phát triển/kiểm thử**, không kết nối với dữ liệu thật.
2. Tạo và cấu hình database bằng bộ cài WarePro (chế độ Standalone hoặc Server). Bộ cài áp dụng schema hiện hành và yêu cầu mật khẩu admin ban đầu do người cài chọn. Chỉ chọn Demo khi muốn dữ liệu mẫu.
3. **Không chạy `Database/database_schema.sql` để cài mới**. Đây là bản tham khảo lịch sử, không thay thế migration của bộ cài và không tạo tài khoản mặc định.
4. Restore, build và test:

   ```powershell
   dotnet restore QuanLyHangHoa/QuanLyHangHoa.sln
   dotnet build QuanLyHangHoa/QuanLyHangHoa.sln --no-restore
   dotnet test QuanLyHangHoa/QuanLyHangHoa.sln --no-restore
   ```

5. Chạy ứng dụng với cấu hình đã tạo bởi installer, hoặc dùng biến môi trường **chỉ dành cho database local thử nghiệm**:

   ```powershell
   $env:WAREPRO_CONNECTION_STRING="Server=.\SQLEXPRESS;Database=WareProDev;Trusted_Connection=True;Encrypt=True;TrustServerCertificate=True"
   dotnet run --project QuanLyHangHoa
   ```

   Khi triển khai qua LAN, dùng chứng chỉ SQL Server hợp lệ, `Encrypt=True;TrustServerCertificate=False`,
   SQL login riêng có quyền hạn tối thiểu, firewall giới hạn máy client và không mở SQL Server ra Internet.
   Không ghi chuỗi kết nối chứa mật khẩu vào repository hoặc log.

Tài khoản mới do quản trị viên tạo nhận mật khẩu tạm ngẫu nhiên, chỉ hiển thị một lần. Người dùng phải thay mật khẩu trước khi vào workspace. Không có tài khoản demo cố định trong script cài mới.

### Build installer từ source

```powershell
dotnet publish QuanLyHangHoa/QuanLyHangHoa.csproj -c Release -r win-x64 --self-contained true -o artifacts/publish/win-x64
dotnet publish WarePro.SetupHelper/WarePro.SetupHelper.csproj -c Release -r win-x64 --self-contained true -o artifacts/setup-helper
ISCC.exe installer/WarePro.iss
```

Xem [hướng dẫn cài đặt Windows](docs/user-guides/WAREPRO_HUONG_DAN_CAI_DAT_WINDOWS.md) và [hợp đồng concurrency](docs/DATABASE_CONCURRENCY.md).

Cần cài Inno Setup 6 và thêm ISCC vào PATH. Chỉ phân phối installer đã kiểm thử trên database cô lập.
Bản build từ source không phải bản cập nhật chính thức đã ký; không tắt kiểm tra chữ ký để chạy auto-update.

## Cấu trúc repository
```text
.
├── QuanLyHangHoa/          # ứng dụng WPF chính
│   ├── Views/              # màn hình và cửa sổ XAML
│   ├── ViewModels/         # trạng thái, command và điều hướng
│   ├── Services/           # nghiệp vụ, dữ liệu, báo cáo, bảo hành
│   ├── Inventory/          # logic ghi sổ và tồn kho
│   ├── Models/             # mô hình dữ liệu
│   ├── Data/               # AppDbContext và ánh xạ EF Core
│   ├── Startup/            # kiểm tra hệ thống khi mở ứng dụng
│   └── Updates/            # kiểm tra và cài bản cập nhật
├── QuanLyHangHoa.Tests/    # kiểm thử tự động
├── WarePro.Core/           # cấu hình và thành phần dùng chung
├── WarePro.SetupHelper/    # hỗ trợ cấu hình SQL khi cài đặt
├── Database/               # seed và công cụ dữ liệu
└── installer/              # cấu hình bộ cài Inno Setup
```

## Thiết kế phần mềm

### Phân lớp

- **View** chỉ hiển thị dữ liệu và chuyển thao tác người dùng thành command.
- **ViewModel** giữ trạng thái màn hình, kiểm tra quyền truy cập và gọi service.
- **Service** thực hiện nghiệp vụ, xác thực lại quyền và mở transaction khi cần.
- **Inventory domain** tập trung quy tắc nhập, xuất, chuyển, điều chỉnh và ghi sổ.
- **EF Core/SQL Server** lưu dữ liệu, áp dụng khóa ngoại, chỉ mục, unique constraint và concurrency token.

### Toàn vẹn dữ liệu

- các thao tác nghiệp vụ liên quan nhiều bảng được ghi trong cùng transaction;
- số lượng tồn, sổ kho, serial, trạng thái chứng từ và audit log được lưu cùng một lần;
- mỗi cặp kho–sản phẩm chỉ có một dòng `StockBalance`;
- `RowVersion` của `StockBalance` là optimistic concurrency token;
- nếu tồn kho đã bị client khác thay đổi, ứng dụng trả lỗi yêu cầu tải lại thay vì âm thầm ghi đè;
- các quy trình nhạy cảm dùng mức cô lập phù hợp và kiểm tra lại dữ liệu trước khi commit.

### Bảo mật và truy vết

- mật khẩu người dùng chỉ lưu dưới dạng BCrypt hash;
- quyền được kiểm tra ở giao diện và kiểm tra lại tại service;
- trạng thái tài khoản hoặc vai trò được đọc lại trước thao tác ghi quan trọng;
- nhật ký lưu người thực hiện, thời điểm, đối tượng và hành động.

## Diagram và đồ án

Sơ đồ và bản thảo đồ án được quản lý ngoài repository phần mềm.

### Phạm vi bảo mật

WarePro là ứng dụng WPF kết nối trực tiếp với database trong mạng đáng tin cậy. Phân quyền trong ứng dụng không phải là ranh giới bảo mật chống một client đã bị sửa mã hoặc người có quyền SQL trực tiếp. Không triển khai database công khai, không dùng SQL admin cho client. Xem [SECURITY.md](SECURITY.md).

## Các view thực tế

| Nhóm | View | Chức năng |
| --- | --- | --- |
| Tổng quan | [DashboardView](QuanLyHangHoa/Views/DashboardView.xaml) | chỉ số kho, bán hàng và bảo hành |
| Danh mục | [ProductView](QuanLyHangHoa/Views/ProductView.xaml) | sản phẩm và thông tin liên quan |
| Tồn kho | [InventoryView](QuanLyHangHoa/Views/InventoryView.xaml) | tồn theo sản phẩm và kho |
| Nhập kho | [StockInView](QuanLyHangHoa/Views/StockInView.xaml) | lập, duyệt và ghi sổ phiếu nhập |
| Xuất kho | [StockOutView](QuanLyHangHoa/Views/StockOutView.xaml) | lập, duyệt và ghi sổ phiếu xuất |
| Chuyển kho | [StockTransferView](QuanLyHangHoa/Views/StockTransferView.xaml) | chuyển hàng giữa các kho |
| Kiểm kê | [StockCountView](QuanLyHangHoa/Views/StockCountView.xaml) | kiểm đếm và tạo điều chỉnh |
| Bảo hành | [WarrantyView](QuanLyHangHoa/Views/WarrantyView.xaml) | tiếp nhận và xử lý hồ sơ bảo hành |
| Báo cáo | [ReportView](QuanLyHangHoa/Views/ReportView.xaml) | báo cáo tồn, nhập, xuất và bảo hành |
| Nhật ký | [AuditLogView](QuanLyHangHoa/Views/AuditLogView.xaml) | tra cứu lịch sử thao tác |
| Người dùng | [AppUserView](QuanLyHangHoa/Views/AppUserView.xaml) | tài khoản, trạng thái và vai trò |
| Cập nhật | [UpdateView](QuanLyHangHoa/Views/UpdateView.xaml) | kiểm tra và cài phiên bản mới |

## Thiết kế phân quyền

Quyền được ánh xạ tập trung trong `AuthorizationService`. Việc ẩn nút ở giao diện chỉ hỗ trợ trải nghiệm; service vẫn kiểm tra lại quyền trước khi thay đổi dữ liệu.

| Vai trò | Quyền chính |
| --- | --- |
| Quản trị viên | toàn bộ quyền, gồm quản lý người dùng |
| Quản lý | toàn bộ quyền trừ quản lý người dùng |
| Nhân viên kho | nhập kho, xuất kho, điều chỉnh tồn và xem báo cáo |
| Nhân viên bán hàng | lập hóa đơn bán và xem báo cáo |
| Nhân viên bảo hành | tạo hồ sơ bảo hành và xem báo cáo |

Máy client thông thường chỉ cần cài ứng dụng WarePro và cấu hình địa chỉ SQL Server. SQL Server chỉ cần cài trên máy chủ dữ liệu hoặc máy chạy độc lập.

## English summary

WarePro is a Vietnamese-language Windows desktop application for stock, inventory transactions, invoices, serial tracking and warranty management. It uses WPF/.NET 8, EF Core and SQL Server. Use the installer to initialize an isolated database with an operator-defined administrator password; build from source with the commands above. The included workbook is a sanitized demo fixture only. Do not use it on an existing business database.

## License

WarePro's original source code is released under the [MIT License](LICENSE). Third-party dependencies remain subject to their own terms; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). SQL Server and distribution tools are separate products.
