using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QuanLyHangHoa.Data;
using QuanLyHangHoa.Models;
using QuanLyHangHoa.Services.DataImport;

namespace QuanLyHangHoa.Tests.Services;

public sealed class PackagedDemoWorkbookTests
{
    private static readonly string RepoRoot = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    [Fact]
    public void Packaged_workbook_has_no_user_or_audit_credentials_and_contacts_are_synthetic()
    {
        using var workbook = new ClosedXML.Excel.XLWorkbook(Path.Combine(RepoRoot, "Database", "warepro_database_seed.xlsx"));
        Assert.DoesNotContain(workbook.Worksheets, sheet => sheet.Name is "AppUser" or "AuditLog" or "Validation_Report");
        foreach (var name in new[] { "Customer", "Supplier" })
        {
            var sheet = workbook.Worksheet(name);
            Assert.All(sheet.RowsUsed().Skip(1), row =>
            {
                Assert.True(row.Cell(4).IsEmpty());
                Assert.EndsWith("@example.invalid", row.Cell(5).GetString());
            });
        }
    }

    [Fact]
    public void Test_sqlite_native_version_is_patched()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT sqlite_version()";
        Assert.True(Version.Parse((string)cmd.ExecuteScalar()!) >= new Version(3, 50, 2));
    }

    [Fact]
    public async Task SeedAsync_imports_the_packaged_demo_workbook_into_a_new_catalog()
    {
        var workbookPath = Path.Combine(
            RepoRoot, "Database", "warepro_database_seed.xlsx");
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using (var foreignKeyCommand = connection.CreateCommand())
        {
            foreignKeyCommand.CommandText = "PRAGMA foreign_keys = ON;";
            foreignKeyCommand.ExecuteNonQuery();
        }

        using (var setup = CreateContext(connection))
        {
            setup.Database.EnsureCreated();
            setup.AppUsers.Add(new AppUser
            {
                Id = 1,
                Username = "admin",
                PasswordHash = "test-hash",
                FullName = "Administrator",
                RoleCode = "Admin",
                CreatedAt = DateTime.UtcNow,
                IsActive = true
            });
            await setup.SaveChangesAsync();
        }

        var seeder = new DatabaseSeeder(
            () => CreateContext(connection),
            workbookPath);

        await seeder.SeedAsync();

        string removedSerialNumber;
        using (var broken = CreateContext(connection))
        {
            var soldSerial = broken.ProductSerials.First(serial =>
                serial.CurrentStatus == "Sold"
                && broken.SalesInvoices.Any(invoice => invoice.StockOutId == broken.StockOutLines
                    .Single(line => line.Id == serial.LastStockOutLineId)
                    .StockOutId));
            soldSerial.LastStockOutLineId = broken.StockOutLines
                .Where(line => !broken.SalesInvoices.Any(invoice => invoice.StockOutId == line.StockOutId))
                .Select(line => line.Id)
                .First();
            soldSerial.CurrentWarehouseId = broken.Warehouses.Select(warehouse => warehouse.Id).First();
            var removedSerial = broken.ProductSerials.First(serial =>
                serial.CurrentStatus == "InStock"
                && !broken.WarrantyCoverages.Any(coverage => coverage.ProductSerialId == serial.Id));
            removedSerialNumber = removedSerial.SerialNumber;
            broken.ProductSerials.Remove(removedSerial);
            broken.WarrantyClaims.Remove(broken.WarrantyClaims.First());
            broken.AuditLogs.RemoveRange(broken.AuditLogs.Where(entry =>
                entry.EntityName == "SystemMaintenance"
                && entry.ActionCode == DatabaseSeeder.DemoRepairActionCode));
            await broken.SaveChangesAsync();
        }

        await seeder.RepairAsync();
        await seeder.RepairAsync();

        using var verification = CreateContext(connection);
        Assert.NotEmpty(verification.Products);
        Assert.NotEmpty(verification.StockIns);
        Assert.NotEmpty(verification.StockOuts);
        Assert.All(verification.StockOuts, stockOut => Assert.Equal(1, stockOut.CreatedBy));
        Assert.NotEmpty(verification.ProductSerials);
        Assert.DoesNotContain(
            verification.ProductSerials,
            serial => serial.SerialNumber == removedSerialNumber);
        Assert.Equal(196, verification.StockOutLines.Count());
        Assert.All(
            verification.ProductSerials.Where(serial => serial.CurrentStatus != "InStock"),
            serial =>
            {
                Assert.Null(serial.CurrentWarehouseId);
                Assert.NotNull(serial.LastStockOutLineId);
                Assert.Contains(
                    verification.StockOutLines,
                    line => line.Id == serial.LastStockOutLineId);
            });
        Assert.Equal(
            190,
            verification.ProductSerials.Count(serial =>
                serial.CurrentStatus == "Sold"
                && verification.SalesInvoices.Any(invoice =>
                    invoice.StockOutId == verification.StockOutLines
                        .Single(line => line.Id == serial.LastStockOutLineId)
                        .StockOutId)));
        Assert.NotEmpty(verification.WarrantyCoverages);
        Assert.NotEmpty(verification.WarrantyClaims);
        Assert.Equal(220, verification.WarrantyCoverages.Count());
        Assert.Equal(50, verification.WarrantyClaims.Count());
        Assert.Single(verification.AuditLogs.Where(entry =>
            entry.EntityName == "SystemMaintenance"
            && entry.ActionCode == DatabaseSeeder.DemoRepairActionCode));
        Assert.All(verification.WarrantyClaims, claim =>
        {
            Assert.Equal(1, claim.ProcessedBy);
            Assert.True(claim.ApprovedBy is null or 1);
            Assert.Contains(
                verification.WarrantyCoverages,
                coverage => coverage.Id == claim.WarrantyCoverageId
                    && coverage.ProductSerialId == claim.ProductSerialId);
        });
    }

    private static AppDbContext CreateContext(SqliteConnection connection) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(connection)
            .Options);
}
