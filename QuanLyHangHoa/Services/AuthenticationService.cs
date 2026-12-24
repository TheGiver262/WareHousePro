using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using System.Text.Json;
using System.Text;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Models;
using BCrypt.Net;

namespace QuanLyHangHoa.Services
{
    public class AuthenticationService
    {
        private readonly DatabaseWriteExecutor _writeExecutor;

        public AuthenticationService(Func<AppDbContext> contextFactory)
        {
            _writeExecutor = new DatabaseWriteExecutor(contextFactory);
        }

        // log đăng nhập không gắn PerformedBy vì chưa có danh tính đã xác thực; chỉ lưu username đã thử
        private static void AddLoginAudit(
            AppDbContext db,
            string actionCode,
            string attemptedUsername,
            DateTime performedAt,
            Guid? operationId,
            int? performedBy = null,
            bool deduplicateSuccess = false)
        {
            var payload = JsonSerializer.Serialize(new { attemptedUsername, operationId });
            if (deduplicateSuccess && db.AuditLogs.Any(log => log.EntityName == "Authentication"
                && log.ActionCode == actionCode && log.AfterJson == payload)) return;
            db.AuditLogs.Add(new AuditLog
            {
                EntityName = "Authentication",
                EntityId = 0,
                ActionCode = actionCode,
                PerformedBy = performedBy,
                PerformedAt = performedAt,
                AfterJson = payload
            });
        }
        public static LoginResult VerifyCredentials(
            AppDbContext db,
            string attemptedUsername,
            string attemptedPassword,
            DateTime attemptedAt,
            Guid? operationId = null,
            Guid? successfulOperationId = null)
        {
            var user = db.AppUsers.SingleOrDefault(item => item.Username == attemptedUsername);

            if (user is null || user.Username != attemptedUsername)
            {
                AddLoginAudit(db, "LoginFailed", attemptedUsername, attemptedAt, operationId);
                return LoginResult.Invalid(0);
            }

            if (!user.IsActive)
            {
                AddLoginAudit(db, "LoginFailed", attemptedUsername, attemptedAt, operationId);
                return LoginResult.Inactive();
            }

            if (user.LockoutUntil.HasValue && user.LockoutUntil.Value > attemptedAt)
            {
                AddLoginAudit(db, "LoginAlreadyLocked", attemptedUsername, attemptedAt, operationId);
                return LoginResult.Locked(user.LockoutUntil);
            }

            var verified = false;
            try
            {
                var stored = user.PasswordHash ?? string.Empty;
                if (stored.StartsWith("$2", StringComparison.Ordinal) && stored.Contains('$'))
                {
                    verified = BCrypt.Net.BCrypt.Verify(attemptedPassword, stored);
                }
            }
            catch
            {
                verified = false;
            }

            if (verified)
            {
                user.LastLoginAt = attemptedAt;
                user.FailedLoginCount = 0;
                user.LockoutUntil = null;
                AddLoginAudit(db, "LoginSucceeded", attemptedUsername, attemptedAt,
                    successfulOperationId ?? operationId, user.Id, deduplicateSuccess: successfulOperationId.HasValue);
                return LoginResult.Success(user);
            }

            user.FailedLoginCount++;
            user.LastFailedLoginAt = attemptedAt;
            if (user.FailedLoginCount >= 10)
            {
                user.LockoutUntil = attemptedAt.AddMinutes(15);
                AddLoginAudit(db, "SuspiciousLoginAttempt", attemptedUsername, attemptedAt, operationId);
                return LoginResult.Locked(user.LockoutUntil);
            }

            if (user.FailedLoginCount >= 5)
            {
                user.LockoutUntil = attemptedAt.AddMinutes(5);
                AddLoginAudit(db, "LoginLocked", attemptedUsername, attemptedAt, operationId);
                return LoginResult.Locked(user.LockoutUntil);
            }

            AddLoginAudit(db, "LoginFailed", attemptedUsername, attemptedAt, operationId);
            return LoginResult.Invalid(user.FailedLoginCount);
        }

        public Task<LoginResult> AuthenticateAsync(
            string username,
            string password,
            Guid operationId,
            CancellationToken cancellationToken = default,
            Guid? successfulOperationId = null)
        {
            // chụp dữ liệu một lần để mọi lần retry và bước xác minh cùng nói về một lần đăng nhập
            var attemptedUsername = username;
            var attemptedPassword = password;
            var attemptedAt = DateTime.Now;
            // An operation-specific audit marker verifies ambiguous commits without comparing
            // timestamps whose precision differs between SQL Server and SQLite.
            var auditPayload = JsonSerializer.Serialize(new { attemptedUsername, operationId = (Guid?)operationId });

            return _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("authentication.login", operationId),
                (db, token) =>
                {
                    var result = VerifyCredentials(db, attemptedUsername, attemptedPassword, attemptedAt, operationId, successfulOperationId);
                    var marker = result.Status == LoginStatus.Success ? successfulOperationId ?? operationId : operationId;
                    auditPayload = JsonSerializer.Serialize(new { attemptedUsername, operationId = (Guid?)marker });
                    return Task.FromResult(result);
                },
                verifySucceeded: (db, token) => VerifyLoginWriteAsync(db, auditPayload, token),
                entityKey: null,
                cancellationToken: cancellationToken);
        }

        private static Task<bool> VerifyLoginWriteAsync(
            AppDbContext db,
            string auditPayload,
            CancellationToken cancellationToken) =>
            db.AuditLogs.AnyAsync(log =>
                log.EntityName == "Authentication" && log.AfterJson == auditPayload,
                cancellationToken);


        public Task ChangePasswordAsync(
            int userId,
            string currentPassword,
            string newPassword,
            byte[] expectedRowVersion,
            Guid operationId,
            CancellationToken cancellationToken = default)
        {
            if (string.IsNullOrWhiteSpace(newPassword) || newPassword.Length < 12 || Encoding.UTF8.GetByteCount(newPassword) > 72)
            {
                throw new InvalidOperationException("Mật khẩu mới phải có ít nhất 12 ký tự và không vượt quá 72 byte UTF-8.");
            }

            if (currentPassword == newPassword)
            {
                throw new InvalidOperationException("Mật khẩu mới không được trùng với mật khẩu cũ.");
            }

            ArgumentNullException.ThrowIfNull(expectedRowVersion);
            // giữ token gốc và hash mới cố định qua retry; mỗi lần thử phải đại diện cùng một yêu cầu đổi mật khẩu
            var rowVersion = expectedRowVersion.ToArray();
            var newHash = BCrypt.Net.BCrypt.HashPassword(newPassword);
            var changedAt = DateTime.Now;

            return _writeExecutor.ExecuteAsync(
                new DatabaseWriteRequest("authentication.change-password", operationId),
                async (db, token) =>
                {
                    var user = await db.AppUsers.SingleOrDefaultAsync(item => item.Id == userId, token)
                        ?? throw new InvalidOperationException("User does not exist.");
                    if (!user.IsActive) throw new InvalidOperationException("Tài khoản không còn hoạt động.");
                    if (string.Equals(user.Username, newPassword, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Mật khẩu mới không được trùng tên tài khoản.");
                    db.Entry(user).Property(item => item.RowVersion).OriginalValue = rowVersion;
                    if (!BCrypt.Net.BCrypt.Verify(currentPassword, user.PasswordHash))
                    {
                        throw new InvalidOperationException("Mật khẩu hiện tại không chính xác.");
                    }

                    user.PasswordHash = newHash;
                    user.LastPasswordChangedAt = changedAt;
                    user.MustChangePassword = false;
                },
                (db, token) => db.AppUsers.AnyAsync(item =>
                    item.Id == userId && item.PasswordHash == newHash &&
                    !item.MustChangePassword && item.RowVersion != rowVersion,
                    token),
                cancellationToken: cancellationToken);
        }
    }
}
