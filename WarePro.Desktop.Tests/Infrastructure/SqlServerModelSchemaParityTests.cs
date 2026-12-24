using Microsoft.EntityFrameworkCore;
using WarePro.Database;

namespace QuanLyHangHoa.Tests.Infrastructure;

public sealed class SqlServerModelSchemaParityTests
{
    [SqlServerConcurrencyFact]
    [Trait("Category", "SqlServerConcurrency")]
    public async Task Replaying_upgrade_on_v12_restores_missing_optional_serial_list_and_all_EF_columns_exist()
    {
        await using var database = SqlServerTestDatabase.FromEnvironment();
        await database.InitializeAsync();
        await using var db = database.CreateContext();
        foreach (var batch in DatabaseSchemaScripts.BaselineBatches)
            await db.Database.ExecuteSqlRawAsync(batch);
        var upgrade = DatabaseSchemaScripts.BuildUpgradeSql(12, "1.2.0");
        await db.Database.ExecuteSqlRawAsync(upgrade);
        // Recreate the layout of a v12 schema installed before the stock-count repair.
        await db.Database.ExecuteSqlRawAsync("ALTER TABLE dbo.StockCountLine DROP COLUMN SerialNumbers;");
        await db.Database.ExecuteSqlRawAsync("""
            ALTER TABLE dbo.StockIn DROP CONSTRAINT CK_StockIn_PurposeCodeV2;
            ALTER TABLE dbo.StockIn ADD CONSTRAINT CK_StockIn_PurposeCode CHECK (PurposeCode IN (N'Purchase',N'OpeningBalance'));
            ALTER TABLE dbo.StockOut DROP CONSTRAINT CK_StockOut_PurposeCodeV2;
            ALTER TABLE dbo.StockOut ADD CONSTRAINT CK_StockOut_PurposeCode CHECK (PurposeCode IN (N'Sale',N'WarrantyReplacement'));
            """);
        await db.Database.ExecuteSqlRawAsync(upgrade);
        await db.Database.ExecuteSqlRawAsync(upgrade);
        var expected = db.Model.GetRelationalModel().Tables.SelectMany(t=>t.Columns.Select(c=>(t.Schema??"dbo")+"."+t.Name+"."+c.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToArray();
        await db.Database.OpenConnectionAsync();
        await using var cmd=db.Database.GetDbConnection().CreateCommand();
        cmd.CommandText="SELECT concat(s.name,'.',t.name,'.',c.name) FROM sys.tables t JOIN sys.schemas s ON t.schema_id=s.schema_id JOIN sys.columns c ON t.object_id=c.object_id;";
        var installed=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var reader=await cmd.ExecuteReaderAsync())
            while(await reader.ReadAsync()) installed.Add(reader.GetString(0));
        var missing=expected.Where(key=>!installed.Contains(key)).ToArray();
        Assert.True(missing.Length==0,$"{missing.Length}/{expected.Length} mapped columns missing: {string.Join(", ",missing)}");
    }
}
