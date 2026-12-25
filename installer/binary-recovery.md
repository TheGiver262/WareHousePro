# Binary upgrade recovery / Khôi phục tệp ứng dụng khi nâng cấp

## English

Run a normal upgrade only as an authorized Windows and database administrator, in a maintenance window with all WarePro clients closed. A Client installation on a shared LAN still uses the explicitly approved database maintenance flow when upgrading; a workstation operator must not attempt a shared SQL migration without the database owner's authorization.

Before changing the database or application files, Setup verifies the registered installation, prior owned-file inventory and destination paths, then saves verified prior application files and uninstall metadata in the administrator/SYSTEM-protected `%ProgramData%\WarePro\BinaryCutover` directory. The installed `warepro-payload.json` records future release ownership; the historical 1.2.0 fixture is supported only for its exact pinned executable and matching original file hashes. Unmanaged files and modified obsolete files are not deleted. An unknown file colliding with a new payload causes setup to stop rather than overwrite it. Same-version repair and downgrade are not supported by this upgrade path. Never run an old uninstaller concurrently: new installers/uninstallers share a Windows mutex, but the earlier uninstaller cannot be retroactively modified.

The transaction records Prepared, Verified, then Committed or RolledBack. A normal failed upgrade first rolls back the database, then verifies and restores the exact old binary files. A successful upgrade verifies every incoming file, then finalizes the database before committing the binary transaction. It must never restore historical binaries after a matching database finalization. Any unverified or interrupted recovery retains the backup; don't delete, rename, edit or reuse it casually.

If an interruption leaves a recovery journal, do not retry a normal upgrade blindly or run the possibly mixed installed helper. An administrator must inspect the database cutover status and installer logs, use the **same verified candidate installer** with the exact registered installation location, and choose an explicit recovery-only mode:

- `/WAREPROMODE=rollback-binary-recovery`: attempts guarded database rollback first, then exact prior binary restoration; matching finalized DB or unproven old DB metadata blocks it.
- `/WAREPROMODE=finalize-binary-recovery`: requires the matching finalized accessible database and verified incoming files; completes backup cleanup, never restores old binaries.

These modes stop before ordinary file installation, even on successful recovery (Setup displays a recovery-completed message rather than proceeding with upgrade). Close the installer, inspect the `rollback-binary-cutover` or `finalize-binary-cutover` exit code in the machine installer log, independently open the correct app version and confirm database integrity, then run a normal upgrade if appropriate. A partial backup without a durable journal requires administrator review; never fabricate a journal or delete the directory without confirming no database/application cutover began.

## Tiếng Việt

Chỉ nâng cấp trong thời gian bảo trì, bằng quản trị viên Windows và cơ sở dữ liệu có thẩm quyền; đóng các máy trạm WarePro trước. Máy trạm dùng SQL Server chung vẫn cần được chủ cơ sở dữ liệu cho phép nếu chạy quy trình bảo trì/nâng cấp; không tự ý nâng cấp schema của máy chủ.

Trước khi thay đổi dữ liệu/tệp ứng dụng, bộ cài xác minh thư mục đăng ký, danh mục tệp sở hữu cũ và đường dẫn, rồi sao lưu tệp cũ có kiểm tra SHA256 cùng thông tin gỡ cài đặt vào thư mục `%ProgramData%\WarePro\BinaryCutover` chỉ quản trị viên/SYSTEM được truy cập. `warepro-payload.json` ghi danh mục sở hữu cho release sau; bản lịch sử 1.2.0 chỉ được nhận diện bằng đúng hash EXE và hash tệp đã duyệt. Tệp riêng của người dùng hoặc tệp cũ đã sửa không bị tự ý xóa; nếu trùng đường dẫn tệp mới nhưng không chứng minh được quyền sở hữu thì bộ cài dừng an toàn. Không hỗ trợ sửa cùng phiên bản hoặc hạ phiên bản theo quy trình nâng cấp này. Không chạy đồng thời trình gỡ bản cũ: bộ cài/gỡ mới có khóa Windows dùng chung, nhưng trình gỡ cũ không thể được sửa hồi tố.

Nếu nâng cấp thất bại, chỉ khôi phục binary cũ sau khi xác minh trạng thái rollback DB; nếu DB đã finalize đúng release thì không quay lại binary cũ. Nếu còn journal/backup sau gián đoạn, giữ nguyên, không tự xóa hoặc chạy helper đã cài có thể bị trộn phiên bản. Quản trị viên kiểm tra journal/trạng thái SQL và dùng chính bộ cài ứng viên đã xác minh, đúng thư mục cài đặt, với một chế độ khôi phục riêng:

- `/WAREPROMODE=rollback-binary-recovery`: kiểm tra/rollback DB rồi mới khôi phục binary cũ; chặn nếu DB đã finalize hoặc không chứng minh được trạng thái DB cũ.
- `/WAREPROMODE=finalize-binary-recovery`: yêu cầu DB đã finalize đúng release và đầy đủ tệp ứng viên; hoàn tất dọn sao lưu, không quay lại binary cũ.

Chế độ này luôn dừng trước bước cài tệp mới, kể cả khi khôi phục thành công. Xem mã thoát helper trong log, mở đúng phiên bản WarePro và kiểm tra dữ liệu rồi mới nâng cấp bình thường nếu cần. Nếu backup dở dang chưa có journal bền vững, quản trị viên phải xác nhận chưa thay đổi DB/tệp ứng dụng trước khi xử lý; không tự tạo journal hoặc xóa backup.
