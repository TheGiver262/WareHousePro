# Hướng dẫn đóng góp / Contributing

## Tiếng Việt

WarePro là ứng dụng mã nguồn mở MIT dành cho quản lý kho và bảo hành trên Windows, sử dụng WPF, .NET 10 và SQL Server.

1. Kiểm tra issue đã có. Với thay đổi lớn về nghiệp vụ, dữ liệu hoặc kiến trúc, nên mở issue để thảo luận trước.
2. Fork repo, tạo nhánh từ `main`; mỗi pull request nên giải quyết một vấn đề.
3. Dùng Windows x64 còn được hỗ trợ, SDK trong `global.json`, và SQL Server thử nghiệm độc lập. Đọc [README](README.md) và [bộ kiểm thử SQL](WarePro.SetupHelper.SqlRegressionTests/README.md).
4. Tại thư mục gốc, chạy khi có môi trường phù hợp:

```powershell
dotnet restore WarePro.sln --locked-mode
dotnet build WarePro.sln -c Release --no-restore
dotnet test WarePro.sln -c Release --no-build --no-restore
```

5. Bổ sung test hồi quy và ca biên. Thay đổi nghiệp vụ phải kiểm tra giao dịch, tồn kho, serial, quyền hạn và dữ liệu cũ nếu liên quan; thay đổi UI kiểm tra cả VI/EN, DPI và kích thước cửa sổ.
6. Kiểm thử SQL có ghi dữ liệu chỉ dùng trên cơ sở dữ liệu có thể hủy, không bao giờ trỏ tới dữ liệu doanh nghiệp. Không đưa khóa, mật khẩu hay bản xuất dữ liệu thật vào log/commit.
7. Gửi PR với lý do, ảnh minh họa nếu sửa UI, kết quả test và giới hạn còn biết. Nếu sửa bộ cài/cập nhật, đọc [quy trình G0–G5](installer/release/README.vi.md); không tự xuất bản hoặc ký gói chính thức.

Giữ các tài liệu tiếng Việt và tiếng Anh nhất quán. Xem [quy tắc ứng xử](CODE_OF_CONDUCT.md), [bảo mật](SECURITY.md) và [giấy phép MIT](LICENSE). Chỉ gửi nội dung bạn có quyền phân phối.

## English

1. Search existing issues and discuss substantial business-rule, schema or architecture changes first.
2. Fork the repository, branch from `main`, and keep each pull request focused.
3. Use supported Windows x64, the SDK pinned in `global.json` and a disposable SQL Server database. Follow [the English README](README.en.md) and the SQL test guide.
4. Run the restore, Release build and test commands above. Add regression tests for defects and edge cases. Check both languages and window sizes for UI changes, and transaction consistency, authorization and recovery for business/data changes.
5. Never point mutating tests at a real business database. Do not commit credentials, production exports or customer information.
6. Include motivation, behavior changes, evidence and known limitations in your PR. Installation or update changes require the [manual release pipeline](installer/release/README.en.md); contributors must not publish or sign official packages without maintainer authorization.

Contributions use the repository's [MIT license](LICENSE). Submit only material you may distribute and follow the [Code of Conduct](CODE_OF_CONDUCT.md).
