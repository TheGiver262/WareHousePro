using System;
using System.IO;
using System.Linq;
using Xunit;

namespace QuanLyHangHoa.Tests.Infrastructure
{
    public sealed class MigrationScriptParityTests
    {
        private static readonly string RepoRoot = Path.GetFullPath(
            Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

        [Fact]
        public void Canonical_v12_and_bundled_migration_do_not_contain_cross_join_auto_grant()
        {
            var canonicalPath = Path.Combine(RepoRoot, "Database", "Schema", "v12-two-step-stock-transfer.sql");
            var bundledPath = Path.Combine(RepoRoot, "WarePro.SetupHelper", "Resources", "WarePro.Migrations.sql");

            Assert.True(File.Exists(canonicalPath), $"Canonical migration script not found at {canonicalPath}");
            Assert.True(File.Exists(bundledPath), $"Bundled migration script not found at {bundledPath}");

            var canonicalSql = File.ReadAllText(canonicalPath);
            var bundledSql = File.ReadAllText(bundledPath);

            Assert.DoesNotContain("CROSS JOIN dbo.Warehouse", canonicalSql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CROSS JOIN dbo.Warehouse", bundledSql, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("CROSS JOIN", canonicalSql, StringComparison.OrdinalIgnoreCase);
        }

        [Fact]
        public void Migration_scripts_contain_consistent_table_definitions()
        {
            var canonicalPath = Path.Combine(RepoRoot, "Database", "Schema", "v12-two-step-stock-transfer.sql");
            var bundledPath = Path.Combine(RepoRoot, "WarePro.SetupHelper", "Resources", "WarePro.Migrations.sql");

            var canonicalSql = File.ReadAllText(canonicalPath);
            var bundledSql = File.ReadAllText(bundledPath);

            var requiredTables = new[]
            {
                "dbo.AppUserWarehouse",
                "dbo.StockTransferReceipt",
                "dbo.StockTransferReceiptLine",
                "dbo.StockTransferReceiptSerial",
                "dbo.StockTransferIncident",
                "dbo.StockTransferIncidentLine",
                "dbo.StockTransferIncidentSerial",
                "dbo.StockTransferIncidentAttachment",
                "dbo.StockTransferLineSerial",
                "dbo.StockTransferOperation"
            };

            foreach (var table in requiredTables)
            {
                Assert.Contains(table, canonicalSql, StringComparison.OrdinalIgnoreCase);
                Assert.Contains(table, bundledSql, StringComparison.OrdinalIgnoreCase);
            }
        }

        [Fact]
        public void Canonical_v12_matches_bundled_v12_block_exactly()
        {
            var canonicalPath = Path.Combine(RepoRoot, "Database", "Schema", "v12-two-step-stock-transfer.sql");
            var bundledPath = Path.Combine(RepoRoot, "WarePro.SetupHelper", "Resources", "WarePro.Migrations.sql");

            var canonicalSql = File.ReadAllText(canonicalPath);
            var bundledSql = File.ReadAllText(bundledPath);

            var v12Header = "-- Schema Version 12: Two-Step Stock Transfer Workflow and Warehouse Assignment";
            var v12NextSection = "-- SchemaArchiveReplaySql";

            var v12StartIndex = bundledSql.IndexOf(v12Header, StringComparison.Ordinal);
            Assert.True(v12StartIndex >= 0, "Schema Version 12 header not found in bundled migrations.");

            var v12EndIndex = bundledSql.IndexOf(v12NextSection, v12StartIndex, StringComparison.Ordinal);
            Assert.True(v12EndIndex > v12StartIndex, "Next migration section not found after Schema Version 12 in bundled migrations.");

            var bundledV12Block = bundledSql[v12StartIndex..v12EndIndex];

            static string Normalize(string text) =>
                string.Join('\n', text.Replace("\r\n", "\n").Trim().Split('\n').Select(line => line.TrimEnd()));

            Assert.Equal(Normalize(canonicalSql), Normalize(bundledV12Block));
        }
    }
}
