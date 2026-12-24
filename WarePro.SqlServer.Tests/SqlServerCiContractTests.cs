using System.Text.RegularExpressions;
using WarePro.Database;

namespace WarePro.SqlServer.Tests;

public sealed class SqlServerCiContractTests
{
    private static readonly string Root = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    [Fact]
    public void Shared_migration_commands_are_ordered_and_go_free()
    {
        var upgrade = DatabaseSchemaScripts.BuildUpgradeSql(12, "1.2.0");
        for (var version = 3; version <= 5; version++)
            Assert.Contains($"IF @CurrentVersion < {version} BEGIN EXEC sys.sp_executesql N'", upgrade, StringComparison.Ordinal);
        for (var version = 6; version <= 12; version++)
            Assert.DoesNotContain($"IF @CurrentVersion < {version}", upgrade, StringComparison.Ordinal);
        Assert.DoesNotContain("IF @CurrentVersion < 1 ", upgrade, StringComparison.Ordinal);
        Assert.DoesNotContain("IF @CurrentVersion < 2 ", upgrade, StringComparison.Ordinal);
        Assert.True(upgrade.IndexOf("COL_LENGTH(''SalesInvoice'', ''PaidAmount'')", StringComparison.Ordinal) < upgrade.IndexOf("UPDATE dbo.SalesInvoice SET PaidAmount", StringComparison.Ordinal));

        Assert.All(DatabaseSchemaScripts.BaselineBatches, AssertHasNoGoBatch);
        AssertHasNoGoBatch(upgrade);
        AssertHasNoGoBatch(DatabaseSchemaScripts.BuildFinalizeSql(12, "1.2.0"));
        Assert.Matches(new Regex(@"(?i)\[RowCount\]\s+INT\s+NOT\s+NULL"), string.Join('\n', DatabaseSchemaScripts.BaselineBatches));
        Assert.Matches(new Regex(@"(?i)\[RowCount\]\s+INT\s+NOT\s+NULL"), upgrade);
    }

    [Fact]
    public void Solution_and_workflow_execute_the_cross_platform_sql_tests()
    {
        var solution = File.ReadAllText(Path.Combine(Root, "WarePro.sln"));
        Assert.Contains("WarePro.SqlServer.Tests", solution, StringComparison.Ordinal);

        var workflow = File.ReadAllText(Path.Combine(Root, ".github", "workflows", "warepro-sqlserver.yml"));
        foreach (var marker in new[]
                 {
                     "ubuntu-latest", "mcr.microsoft.com/mssql/server:2022-latest", "openssl rand",
                     "add-mask", "sqlcmd", "dotnet test", "WarePro.SqlServer.Tests.csproj", "if: always()",
                     "docker rm -f"
                 })
            Assert.Contains(marker, workflow, StringComparison.Ordinal);
        Assert.Contains(SqlServerTestDatabase.ConnectionStringVariable, workflow, StringComparison.Ordinal);
        Assert.Contains("workflow_dispatch:", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("pull_request:", workflow, StringComparison.Ordinal);
        Assert.DoesNotContain("push:", workflow, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(Root, "installer", "release", "Invoke-WareProRelease.ps1")));
    }

    [Fact]
    public void Schema_version_6_comes_from_checked_in_common_write_safety_script()
    {
        var canonical = File.ReadAllText(Path.Combine(
            Root, "Database", "Schema", "v6-common-write-safety.sql"));

        Assert.Equal(Normalize(canonical), Normalize(DatabaseSchemaScripts.SchemaVersion6));
    }

    [Fact]
    public void Schema_version_7_comes_from_checked_in_invoice_void_script()
    {
        var canonical = File.ReadAllText(Path.Combine(
            Root, "Database", "Schema", "v7-invoice-void-open-claim.sql"));

        Assert.Equal(Normalize(canonical), Normalize(DatabaseSchemaScripts.SchemaVersion7));
        Assert.Contains("OpenProductSerialId", canonical, StringComparison.Ordinal);
        Assert.Contains("UX_WarrantyClaim_OpenProductSerialId", canonical, StringComparison.Ordinal);
        Assert.Contains("ON dbo.WarrantyClaim(ProductSerialId)", canonical, StringComparison.Ordinal);
        Assert.Contains("WHERE [Status] <> N''Closed'' AND [Status] <> N''Rejected''", canonical, StringComparison.Ordinal);
    }

    [Fact]
    public void Schema_version_9_comes_from_checked_in_login_audit_script()
    {
        var canonical = File.ReadAllText(Path.Combine(
            Root, "Database", "Schema", "v9-nullable-login-audit-performer.sql"));

        Assert.Equal(Normalize(canonical), Normalize(DatabaseSchemaScripts.SchemaVersion9));
        Assert.Contains("ALTER TABLE dbo.AuditLog ALTER COLUMN PerformedBy INT NULL", canonical, StringComparison.Ordinal);
        Assert.Contains("ON DELETE SET NULL", canonical, StringComparison.Ordinal);
    }

    [Fact]
    public void Schema_version_11_comes_from_checked_in_document_counter_script()
    {
        var canonical = File.ReadAllText(Path.Combine(
            Root, "Database", "Schema", "v11-document-number-counter.sql"));

        Assert.Equal(Normalize(canonical), Normalize(DatabaseSchemaScripts.SchemaVersion11));
        Assert.Contains("CREATE TABLE dbo.DocumentNumberCounter", canonical, StringComparison.Ordinal);
        Assert.Contains("PK_DocumentNumberCounter", canonical, StringComparison.Ordinal);
        Assert.Contains("AllocateDocumentNumber", canonical, StringComparison.Ordinal);
        Assert.Contains("existingMapping.UnitId = product.DefaultUnitId", canonical, StringComparison.Ordinal);
        Assert.Contains("UPDLOCK, HOLDLOCK", canonical, StringComparison.Ordinal);
    }

    private static void AssertHasNoGoBatch(string sql) =>
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*GO\s*(?:--.*)?$"), sql);

    private static string Normalize(string sql) => sql.Trim();
}
