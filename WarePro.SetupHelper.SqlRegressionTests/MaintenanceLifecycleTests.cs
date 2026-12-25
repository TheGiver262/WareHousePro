using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using Microsoft.Data.SqlClient;
using WarePro.SetupHelper;
using Xunit;

public sealed class MaintenanceLifecycleTests
{
    [Theory]
    [InlineData("prepared-rollback-twice")]
    [InlineData("fresh")]
    [InlineData("wrong-release")]
    [InlineData("valid-backup")]
    [InlineData("upgrade-restore-twice")]
    [InlineData("finalized-unlock-retry")]
    [InlineData("rollback-after-finalized")]
    [InlineData("backup-missing")]
    [InlineData("finalize-missing")]
    [InlineData("binary-finalized-guard")]
    public async Task Commands_respect_database_lifecycle(string scenario)
    {
        var raw = Environment.GetEnvironmentVariable("WAREPRO_SQLSERVER_TEST_CONNECTION_STRING");
        Assert.False(string.IsNullOrWhiteSpace(raw), "Run only against a disposable loopback SQL instance.");
        var master = new SqlConnectionStringBuilder(raw) { Pooling = false };
        Assert.Equal("master", master.InitialCatalog, ignoreCase:true);
        Assert.Matches(@"^(tcp:)?(127\.0\.0\.1|localhost)(,\d+)?$", master.DataSource);
        var dbName = "WarePro_QA_Admin_" + Guid.NewGuid().ToString("N");
        var target = new SqlConnectionStringBuilder(master.ConnectionString) { InitialCatalog = dbName, Pooling = true, ApplicationName="WarePro.QA." + dbName };
        var version = new Version(1,2,0);
        var secret = Path.Combine(Path.GetTempPath(), dbName + ".txt");
        void WriteProtectedFixture(string password)
        {
            using var identity = WindowsIdentity.GetCurrent();
            var acl = new FileSecurity();
            acl.SetAccessRuleProtection(true, false);
            acl.AddAccessRule(new FileSystemAccessRule(identity.User!, FileSystemRights.FullControl, AccessControlType.Allow));
            using var output = new FileInfo(secret).Create(FileMode.CreateNew, FileSystemRights.FullControl, FileShare.None, 4096, FileOptions.None, acl);
            output.Write(Encoding.UTF8.GetBytes(password));
        }
        async Task<object?> Query(string connectionString, string statement)
        {
            await using var conn = new SqlConnection(connectionString);
            await conn.OpenAsync();
            await using var cmd = conn.CreateCommand();
            cmd.CommandText=statement;
            return await cmd.ExecuteScalarAsync();
        }
        try
        {
            if (scenario is "rollback-after-finalized" or "wrong-release")
            {
                await Query(master.ConnectionString, $"CREATE DATABASE [{dbName}]");
                var np = new SqlConnectionStringBuilder(target.ConnectionString) { Pooling = false };
                await Query(np.ConnectionString, "CREATE TABLE dbo.__WareProUpgradeCutover(Id int primary key, Status nvarchar(20),BackupPath nvarchar(4000),PreparedByVersion nvarchar(30),ExpectedSchema int,InstallerCreatedDatabase bit); INSERT INTO dbo.__WareProUpgradeCutover VALUES(1,'Finalized',NULL,'1.2.0',12,1); CREATE TABLE dbo.QA_SyntheticRecord (id int); INSERT INTO dbo.QA_SyntheticRecord VALUES (7);");
                if (scenario == "wrong-release")
                {
                    await Query(np.ConnectionString,"UPDATE dbo.__WareProUpgradeCutover SET Status='Prepared', PreparedByVersion='1.1.0';");
                    await Assert.ThrowsAnyAsync<Exception>(() => DatabaseUpgradeRunner.RollbackAsync(np.ConnectionString,version,12,default));
                    Assert.Equal(7, Convert.ToInt32(await Query(np.ConnectionString,"SELECT id FROM dbo.QA_SyntheticRecord;")));
                    return;
                }
                WriteProtectedFixture("short");
                await Assert.ThrowsAnyAsync<Exception>(() => DatabaseUpgradeRunner.PrepareAsync(np.ConnectionString,version,12,secret,default));
                await DatabaseUpgradeRunner.RollbackAsync(np.ConnectionString, version,12,default);
                Assert.Equal(7, Convert.ToInt32(await Query(np.ConnectionString,"SELECT id FROM dbo.QA_SyntheticRecord;")));
            }
            else if (scenario == "prepared-rollback-twice")
            {
                WriteProtectedFixture(Guid.NewGuid().ToString("N"));
                await DatabaseUpgradeRunner.PrepareAsync(target.ConnectionString,version,12,secret,default);
                await DatabaseUpgradeRunner.RollbackAsync(target.ConnectionString,version,12,default);
                await DatabaseUpgradeRunner.RollbackAsync(target.ConnectionString,version,12,default);
                Assert.Equal(DBNull.Value,await Query(master.ConnectionString,$"SELECT DB_ID(N'{dbName}')"));
            }
            else if (scenario is "fresh" or "valid-backup" or "upgrade-restore-twice" or "finalized-unlock-retry" or "binary-finalized-guard")
            {
                if (scenario == "fresh")
                {
                    // Execute the actual installer permission probe on the disposable SQL instance.
                    await using var connection = new SqlConnection(master.ConnectionString);
                    await connection.OpenAsync();
                    Assert.True(await SqlSetupProbe.CanCreateDatabaseAsync(connection, default));
                    Assert.Equal(DBNull.Value, await Query(master.ConnectionString, $"SELECT DB_ID(N'{dbName}')"));
                }
                WriteProtectedFixture(Guid.NewGuid().ToString("N"));
                await DatabaseUpgradeRunner.PrepareAsync(target.ConnectionString,version,12,secret,default);
                await DatabaseUpgradeRunner.FinalizeAsync(target.ConnectionString,version,12,default);
                Assert.Equal("Finalized", await Query(target.ConnectionString,"SELECT Status FROM dbo.__WareProUpgradeCutover WHERE Id=1;"));
                Assert.Equal(1,await Query(target.ConnectionString,"SELECT COUNT(*) FROM dbo.AppUser;"));
                Assert.Equal(1, await Query(target.ConnectionString, $"SELECT APPLOCK_TEST('public','WAREPRO:SCHEMAMAINTENANCE:{dbName.ToUpperInvariant()}','Shared','Session')"));
                if (scenario == "binary-finalized-guard")
                {
                    var admin = new SqlConnectionStringBuilder(target.ConnectionString) { Pooling = false };
                    var next = new Version(1,3,0);
                    await Query(admin.ConnectionString,"CREATE TABLE dbo.QA_SyntheticRecord(id int); INSERT INTO dbo.QA_SyntheticRecord VALUES (7);");
                    var priorState = await DatabaseUpgradeRunner.ReadBinaryDatabaseStateAsync(target.ConnectionString, default);
                    Assert.True(priorState.Ready); Assert.Equal(12, priorState.Schema); Assert.Equal("1.2.0", priorState.AppliedByAppVersion);
                    await DatabaseUpgradeRunner.AssertFinalizedForBinaryAsync(target.ConnectionString, version, 12, default);
                    await Assert.ThrowsAsync<DatabaseUpgradeException>(() => DatabaseUpgradeRunner.RollbackAsync(target.ConnectionString, version, 12, default, requireNotFinalized: true));
                    await DatabaseUpgradeRunner.RollbackAsync(target.ConnectionString, next, 12, default, requireNotFinalized: true);
                    await DatabaseUpgradeRunner.PrepareAsync(target.ConnectionString, next, 12, null, default);
                    await Assert.ThrowsAsync<DatabaseUpgradeException>(() => DatabaseUpgradeRunner.AssertFinalizedForBinaryAsync(target.ConnectionString, next, 12, default));
                    await Query(admin.ConnectionString,"UPDATE dbo.QA_SyntheticRecord SET id=8;");
                    await DatabaseUpgradeRunner.RollbackAsync(target.ConnectionString, next, 12, default, requireNotFinalized: true);
                    await DatabaseUpgradeRunner.RollbackAsync(target.ConnectionString, next, 12, default, requireNotFinalized: true);
                    Assert.Equal(7, await Query(admin.ConnectionString,"SELECT id FROM dbo.QA_SyntheticRecord;"));
                    Assert.Equal("1.2.0", await Query(admin.ConnectionString,"SELECT AppliedByAppVersion FROM dbo.__WareProSchemaVersion WHERE Id=1;"));
                    Assert.True(priorState.SamePrior(await DatabaseUpgradeRunner.ReadBinaryDatabaseStateAsync(target.ConnectionString, default)));
                    await DatabaseUpgradeRunner.PrepareAsync(target.ConnectionString, next, 12, null, default);
                    await DatabaseUpgradeRunner.FinalizeAsync(target.ConnectionString, next, 12, default);
                    await DatabaseUpgradeRunner.AssertFinalizedForBinaryAsync(target.ConnectionString, next, 12, default);
                    await Assert.ThrowsAsync<DatabaseUpgradeException>(() => DatabaseUpgradeRunner.RollbackAsync(target.ConnectionString, next, 12, default, requireNotFinalized: true));
                    Assert.Equal(7, await Query(admin.ConnectionString,"SELECT id FROM dbo.QA_SyntheticRecord;"));
                    Assert.Equal("1.3.0", await Query(admin.ConnectionString,"SELECT AppliedByAppVersion FROM dbo.__WareProSchemaVersion WHERE Id=1;"));
                    var finalState = await DatabaseUpgradeRunner.ReadBinaryDatabaseStateAsync(target.ConnectionString, default);
                    Assert.True(priorState.SameTarget(finalState)); Assert.True(finalState.Ready); Assert.Equal("1.3.0", finalState.MinimumClientVersion);
                }
                if (scenario == "finalized-unlock-retry")
                {
                    var admin = new SqlConnectionStringBuilder(target.ConnectionString) { Pooling=false };
                    await Query(admin.ConnectionString,"CREATE TABLE dbo.QA_SyntheticRecord(id int); INSERT INTO dbo.QA_SyntheticRecord VALUES (7);");
                    var before = await Query(admin.ConnectionString,"SELECT CompletedAtUtc FROM dbo.__WareProUpgradeCutover WHERE Id=1;");
                    // Simulate interruption after the transaction commits Finalized but before access is reopened.
                    await Query(master.ConnectionString,$"ALTER DATABASE [{dbName}] SET RESTRICTED_USER WITH ROLLBACK IMMEDIATE;");
                    await Assert.ThrowsAsync<DatabaseUpgradeException>(() => DatabaseUpgradeRunner.FinalizeAsync(target.ConnectionString,new Version(1,2,1),12,default));
                    Assert.Equal("RESTRICTED_USER",await Query(master.ConnectionString,$"SELECT user_access_desc FROM sys.databases WHERE name=N'{dbName}'"));
                    Assert.Equal(7,await Query(admin.ConnectionString,"SELECT id FROM dbo.QA_SyntheticRecord;"));
                    await DatabaseUpgradeRunner.FinalizeAsync(target.ConnectionString,version,12,default);
                    Assert.Equal("MULTI_USER",await Query(master.ConnectionString,$"SELECT user_access_desc FROM sys.databases WHERE name=N'{dbName}'"));
                    await DatabaseUpgradeRunner.FinalizeAsync(target.ConnectionString,version,12,default);
                    Assert.Equal(7,await Query(admin.ConnectionString,"SELECT id FROM dbo.QA_SyntheticRecord;"));
                    Assert.Equal(before,await Query(admin.ConnectionString,"SELECT CompletedAtUtc FROM dbo.__WareProUpgradeCutover WHERE Id=1;"));
                }
                if (scenario == "upgrade-restore-twice")
                {
                    var admin = new SqlConnectionStringBuilder(target.ConnectionString) { Pooling=false };
                    await Query(admin.ConnectionString,"CREATE TABLE dbo.QA_SyntheticRecord(id int); INSERT INTO dbo.QA_SyntheticRecord VALUES (7);");
                    await DatabaseUpgradeRunner.PrepareAsync(target.ConnectionString,version,12,null,default);
                    await Query(admin.ConnectionString,"UPDATE dbo.QA_SyntheticRecord SET id=8;");
                    await DatabaseUpgradeRunner.RollbackAsync(target.ConnectionString,version,12,default);
                    await DatabaseUpgradeRunner.RollbackAsync(target.ConnectionString,version,12,default);
                    Assert.Equal(7,await Query(admin.ConnectionString,"SELECT id FROM dbo.QA_SyntheticRecord;"));
                    Assert.Equal("MULTI_USER",await Query(master.ConnectionString,$"SELECT user_access_desc FROM sys.databases WHERE name=N'{dbName}'"));
                }
                if (scenario == "valid-backup")
                {
                    var path = await DatabaseUpgradeRunner.BackupAsync(target.ConnectionString, default);
                    Assert.Contains(dbName, path);
                }
            }
            else
            {
                if (scenario=="backup-missing")
                    await Assert.ThrowsAnyAsync<Exception>(() => DatabaseUpgradeRunner.BackupAsync(target.ConnectionString, default));
                else
                    await Assert.ThrowsAnyAsync<Exception>(() => DatabaseUpgradeRunner.FinalizeAsync(target.ConnectionString,version,12,default));
                Assert.Equal(DBNull.Value,await Query(master.ConnectionString,$"SELECT DB_ID(N'{dbName}')"));
            }
        }
        finally
        {
            File.Delete(secret);
            await Query(master.ConnectionString, $"IF DB_ID(N'{dbName}') IS NOT NULL BEGIN ALTER DATABASE [{dbName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{dbName}]; END");
        }
    }
}
