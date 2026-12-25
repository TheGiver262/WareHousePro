# Chính sách bảo mật / Security policy

## Tiếng Việt

### Phạm vi triển khai

WarePro là ứng dụng desktop kết nối trực tiếp SQL Server, dùng trên mạng LAN đáng tin cậy hoặc máy trạm cục bộ. Không đưa SQL Server trực tiếp ra internet. Dùng tài khoản SQL có quyền tối thiểu cho ứng dụng, tài khoản riêng có quyền nâng cấp schema, TLS với chứng chỉ máy chủ đáng tin cậy khi kết nối từ xa và sao lưu cơ sở dữ liệu. Không sao chép cấu hình tin cậy của môi trường phát triển sang triển khai thật. Kiểm tra quyền trong ứng dụng không bảo vệ trước người có thông tin đăng nhập trực tiếp vào database hoặc máy khách đã sửa đổi.

### Xác thực và dữ liệu

Cài mới phải thiết lập mật khẩu quản trị qua quy trình cài đặt được hỗ trợ. Đổi mật khẩu tạm thời khi đăng nhập lần đầu. Workbook demo đã làm sạch chỉ dùng để minh họa, không khởi tạo cơ sở dữ liệu sản xuất từ schema demo cũ. Không commit dữ liệu thật, khóa riêng, thông tin xác thực hay thông tin cá nhân.

### Báo cáo lỗ hổng

Dùng chức năng [báo cáo lỗ hổng riêng tư trên GitHub](https://github.com/TheGiver262/WareHousePro/security/advisories/new). Nêu phiên bản, các bước tái hiện bằng dữ liệu giả lập và ảnh hưởng dự kiến. Không đăng thông tin xác thực, dữ liệu khách hàng, log nhạy cảm hoặc chi tiết khai thác ở issue công khai. Nếu tính năng báo cáo riêng tư chưa khả dụng, chỉ mở issue yêu cầu kênh liên hệ riêng (không chứa chi tiết lỗ hổng). Dự án không cam kết thời hạn hỗ trợ cố định.

### Bản được hỗ trợ

Bản phát hành hiện được hỗ trợ là [v1.3.0](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0). Ưu tiên bản phát hành mới nhất trên hệ điều hành, .NET và SQL Server còn được hỗ trợ. Các gói cập nhật chính thức phải qua xác minh chữ ký ECDSA của manifest và mã băm của bộ cài; chữ ký manifest không phải Authenticode của Windows. Bản tự build không phải bản phát hành chính thức.

## English

### Deployment boundary

WarePro is a desktop client with direct SQL Server connectivity, intended for a trusted LAN or local workstation. Do not expose the SQL Server directly to the internet. Use a restricted SQL principal for application access, a separate privileged identity for schema maintenance, TLS with a trusted server certificate for remote connections, and database backups. The default local-development trust options must not be copied into production. Application role checks are not a security boundary against users with direct database credentials or modified clients.

### Authentication and demo data

A fresh installation must obtain its administrator password from the supported setup workflow. Never provision a real database with historical demo schemas. The sanitized workbook is an opt-in demonstration fixture only. Change any temporary password on first sign-in. Do not commit live exports, private keys, credentials or personal data.

### Reporting

Use [GitHub private vulnerability reporting](https://github.com/TheGiver262/WareHousePro/security/advisories/new). Avoid posting credentials, customer data, sensitive logs or working exploitation details in public issues. Include the affected version, reproduction steps using synthetic data and expected impact. If private reporting is unavailable, open an issue requesting a private contact channel without revealing vulnerability details. No support response SLA is promised.

### Supported builds

The currently supported release is [v1.3.0](https://github.com/TheGiver262/WareHousePro/releases/tag/v1.3.0). Prefer the latest release on a currently supported Windows, .NET and SQL Server version. Official update packages must pass the pinned ECDSA manifest-signature and installer-hash checks. Manifest signing is not Windows Authenticode. Source builds are not signed official releases.
