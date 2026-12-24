using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services;
using QuanLyHangHoa.Tests.Helpers;
using Xunit;
using System;
using System.Linq;

namespace QuanLyHangHoa.Tests.Services;

public class AuthenticationServiceTests
{
    [Theory]
    [InlineData("' OR 1=1 --", "anything")]
    [InlineData("tester", "' OR 1=1 --")]
    [InlineData("tester'; DROP TABLE AppUser; --", "anything")]
    public async Task Authenticate_rejects_sql_injection_payloads(
        string attemptedUsername,
        string attemptedPassword)
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();

        var passwordHash = BCrypt.Net.BCrypt.HashPassword("correct-password");
        using (var seedContext = CreateContext(connection))
        {
            seedContext.Database.EnsureCreated();
            seedContext.AppUsers.Add(new AppUser
            {
                Id = 12,
                FullName = "Injection Test User",
                Username = "tester",
                PasswordHash = passwordHash,
                RoleCode = "Staff",
                IsActive = true
            });
            seedContext.SaveChanges();
        }

        var service = new AuthenticationService(() => CreateContext(connection));

        var result = await service.AuthenticateAsync(
            attemptedUsername,
            attemptedPassword,
            Guid.NewGuid());

        Assert.Equal(LoginStatus.InvalidCredentials, result.Status);
        Assert.Null(result.User);

        using var assertContext = CreateContext(connection);
        var persistedUser = Assert.Single(assertContext.AppUsers);
        Assert.Equal("tester", persistedUser.Username);
        Assert.True(BCrypt.Net.BCrypt.Verify("correct-password", persistedUser.PasswordHash));
    }

    [Fact]
    public async Task ChangePassword_updates_password_when_current_password_matches()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        
        var oldPassHash = BCrypt.Net.BCrypt.HashPassword("old-pass");
        
        using (var seedContext = CreateContext(connection))
        {
            seedContext.Database.EnsureCreated();
            seedContext.AppUsers.Add(new AppUser
            {
                Id = 10,
                FullName = "Test User",
                Username = "tester",
                PasswordHash = oldPassHash,
                RoleCode = "Staff",
                IsActive = true
            });
            seedContext.SaveChanges();
        }

        var service = new AuthenticationService(() => CreateContext(connection));

        await service.ChangePasswordAsync(10, "old-pass", "new-pass-2026", RowVersion(connection, 10), Guid.NewGuid());

        using var assertContext = CreateContext(connection);
        var user = assertContext.AppUsers.Single(u => u.Id == 10);
        Assert.True(BCrypt.Net.BCrypt.Verify("new-pass-2026", user.PasswordHash));
    }

    [Fact]
    public async Task ChangePassword_rejects_wrong_current_password()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        
        var oldPassHash = BCrypt.Net.BCrypt.HashPassword("old-pass");
        
        using (var seedContext = CreateContext(connection))
        {
            seedContext.Database.EnsureCreated();
            seedContext.AppUsers.Add(new AppUser
            {
                Id = 11,
                FullName = "Test User",
                Username = "tester",
                PasswordHash = oldPassHash,
                RoleCode = "Staff",
                IsActive = true
            });
            seedContext.SaveChanges();
        }

        var service = new AuthenticationService(() => CreateContext(connection));

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.ChangePasswordAsync(
                11,
                "wrong-pass",
                "new-pass-2026",
                RowVersion(connection, 11),
                Guid.NewGuid()));

        Assert.Equal("Mật khẩu hiện tại không chính xác.", ex.Message);
        
        using var assertContext = CreateContext(connection);
        var user = assertContext.AppUsers.Single(u => u.Id == 11);
        Assert.True(BCrypt.Net.BCrypt.Verify("old-pass", user.PasswordHash));
    }

    [Theory]
    [InlineData("short")]
    [InlineData("        ")]
    public async Task Weak_password_change_is_rejected_before_database_access(string weakPassword)
    {
        var service = new AuthenticationService(() => throw new Exception("Database must not be opened"));
        await Assert.ThrowsAsync<InvalidOperationException>(async () =>
            await service.ChangePasswordAsync(10, "old-password", weakPassword, [], Guid.NewGuid()));
    }

    [Fact]
    public void Login_write_defines_natural_commit_verification()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", ".."));
        var source = File.ReadAllText(Path.Combine(
            repoRoot, "WarePro.Desktop", "Services", "AuthenticationService.cs"));
        var methodStart = source.IndexOf("AuthenticateAsync(", StringComparison.Ordinal);
        var methodEnd = source.IndexOf("ChangePasswordAsync(", methodStart, StringComparison.Ordinal);
        var method = source[methodStart..methodEnd];

        Assert.Contains("verifySucceeded: (db, token) => VerifyLoginWriteAsync(", method);
    }

    [Fact]
    public void Login_audit_uses_the_commit_verification_timestamp()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(
            AppContext.BaseDirectory, "..", "..", "..", ".."));
        var source = File.ReadAllText(Path.Combine(
            repoRoot, "WarePro.Desktop", "Services", "AuthenticationService.cs"));

        Assert.Contains(
            "AddLoginAudit(db, \"LoginFailed\", attemptedUsername, attemptedAt, operationId)",
            source);
        Assert.Contains("PerformedAt = performedAt", source);
    }

    private static byte[] RowVersion(SqliteConnection connection, int userId)
    {
        using var db = CreateContext(connection);
        return db.AppUsers.AsNoTracking().Single(user => user.Id == userId).RowVersion;
    }

    private static AppDbContext CreateContext(SqliteConnection connection)
    {
        return DatabaseHelper.CreateContext(connection);
    }
}
