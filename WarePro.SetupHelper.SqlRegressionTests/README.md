# Kiểm tra vòng đời cài đặt trên SQL Server thật

Bộ này chạy mã Prepare / Finalize / Backup / Rollback mà `WarePro.SetupHelper` sử dụng. Nó không chạy trình cài, không sửa registry và không dùng Windows Credential Manager. Bộ unit test giao diện/desktop không thay thế bộ này.

**Chỉ dùng SQL Server thử nghiệm có thể hủy, tại localhost. Tuyệt đối không đặt chuỗi kết nối của khách hàng.** Đặt biến môi trường `WAREPRO_SQLSERVER_TEST_CONNECTION_STRING` trỏ vào database `master` của instance đó; tài khoản thử phải có quyền tạo database, backup và restore. Không lưu chuỗi kết nối vào Git.

```powershell
dotnet test WarePro.SetupHelper.SqlRegressionTests/WarePro.SetupHelper.SqlRegressionTests.csproj -c Release
```

Ma trận kiểm tra: cài mới với cấu hình pooling mặc định; giải phóng khóa cho phiên game/app nghiệp vụ sau finalize; rollback lặp lại trên database mới và database nâng cấp; không rollback bản đã Finalized hoặc sai phiên bản; không tự tạo database khi backup/finalize; backup kèm RESTORE VERIFYONLY và khôi phục bản ghi giả từ bản sao thực. Mỗi ca có database tạm tên ngẫu nhiên riêng và chỉ xóa database đó; chạy trên container dùng một lần vì các file backup trên SQL Server được giữ lại.

Bắt buộc chạy riêng bộ này trước khi phát hành installer. Vẫn cần diễn tập installer có chữ ký trên Windows VM sạch, đặc biệt trường hợp mất điện hay tiến trình bị ngắt giữa các bước bảo trì.
