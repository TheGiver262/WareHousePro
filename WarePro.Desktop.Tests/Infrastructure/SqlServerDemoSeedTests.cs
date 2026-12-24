using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services.DataImport;
using WarePro.Database;

namespace QuanLyHangHoa.Tests.Infrastructure;

public sealed class SqlServerDemoSeedTests
{
    [SqlServerConcurrencyFact]
    [Trait("Category", "SqlServerConcurrency")]
    public async Task Fresh_migrated_database_accepts_full_sanitized_workbook()
    {
        // The helper accepts only an explicit master connection, creates its own random
        // WarePro_ConcurrencyTest_ database, and drops only that database at disposal.
        await using var database = SqlServerTestDatabase.FromEnvironment();
        await database.InitializeAsync();

        await using (var db = database.CreateContext())
        {
            foreach (var batch in DatabaseSchemaScripts.BaselineBatches)
                await db.Database.ExecuteSqlRawAsync(batch);

            await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildUpgradeSql(12, "1.2.0"));
            var admin = new AppUser
            {
                Username = "demo-test-admin",
                FullName = "Synthetic Test Administrator",
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString("N")),
                RoleCode = "Admin",
                CreatedAt = DateTime.UtcNow,
                IsActive = true
            };
            db.AppUsers.Add(admin);
            await db.SaveChangesAsync();
            Assert.Equal(1, admin.Id);
            await db.Database.ExecuteSqlRawAsync(DatabaseSchemaScripts.BuildFinalizeSql(12, "1.2.0"));
        }

        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var workbook = Path.Combine(root, "Database", "warepro_database_seed.xlsx");
        Assert.True(File.Exists(workbook));
        await new DatabaseSeeder(database.CreateContext, workbook).SeedAsync();

        await using var verified = database.CreateContext();
        Assert.Equal(50, await verified.Products.CountAsync());
        Assert.Equal(100, await verified.PurchaseInvoices.CountAsync());
        Assert.Equal(100, await verified.SalesInvoices.CountAsync());
        Assert.Equal(50, await verified.WarrantyClaims.CountAsync());
        Assert.True(await verified.PurchaseInvoices.AnyAsync(invoice => invoice.PaidAmount == 0));
        Assert.True(await verified.SalesInvoices.AnyAsync(invoice => invoice.PaidAmount == 0));
        Assert.Equal(50, (await verified.WarrantyClaims.Select(claim => new
        {
            claim.ExpectedReturnDate,
            claim.ManufacturerExpectedReturnDate,
            claim.ManufacturerName,
            claim.ManufacturerTrackingCode
        }).ToListAsync()).Count);
    }
}
