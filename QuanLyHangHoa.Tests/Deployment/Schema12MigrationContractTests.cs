using System;
using System.IO;
using QuanLyHangHoa.Services;
using WarePro.Database;
using Xunit;

namespace QuanLyHangHoa.Tests.Deployment;

public sealed class Schema12MigrationContractTests
{
    private static readonly string RepoRoot = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    [Fact]
    public void Schema_12_script_contains_required_two_step_tables_and_seeds()
    {
        var sql = File.ReadAllText(Path.Combine(RepoRoot, "Database", "Schema", "v12-two-step-stock-transfer.sql"));

        Assert.Contains("CREATE TABLE dbo.AppUserWarehouse", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE dbo.StockTransferLineSerial", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE dbo.StockTransferReceipt", sql, StringComparison.Ordinal);
        Assert.Contains("CREATE TABLE dbo.StockTransferIncident", sql, StringComparison.Ordinal);
        Assert.Contains("N''InTransit''", sql, StringComparison.Ordinal);
        Assert.Contains("N''DefectiveArea''", sql, StringComparison.Ordinal);
        Assert.Contains("[Version] = 12", sql, StringComparison.Ordinal);
    }

    [Fact]
    public void Schema_12_is_registered_in_core_scripts()
    {
        Assert.False(string.IsNullOrWhiteSpace(DatabaseSchemaScripts.SchemaVersion12));
    }

    [Fact]
    public void Database_compatibility_reports_schema_12_as_current()
    {
        var service = new DatabaseCompatibilityService();
        var result = service.Evaluate(12);

        Assert.Equal(DatabaseCompatibilityStatus.Compatible, result.Status);
        Assert.Equal(12, DatabaseCompatibilityService.CurrentSchemaVersion);
    }
}