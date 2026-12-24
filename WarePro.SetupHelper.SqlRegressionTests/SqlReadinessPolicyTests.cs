using Microsoft.Data.SqlClient;
using WarePro.SetupHelper;
using Xunit;

public sealed class SqlReadinessPolicyTests
{
    [Fact]
    public void Detection_uses_one_bounded_local_integrated_login_with_unchanged_transport()
    {
        var target = SqlSetupProbe.CreateDetectionTarget(@".\SQLEXPRESS");
        Assert.Equal(15, target.ConnectTimeout);
        Assert.Equal(0, target.ConnectRetryCount);
        Assert.Equal(@".\SQLEXPRESS", target.DataSource);
        Assert.Equal("master", target.InitialCatalog);
        Assert.True(target.IntegratedSecurity);
        Assert.True(target.TrustServerCertificate);
        Assert.Equal(SqlConnectionEncryptOption.Optional, target.Encrypt);
        Assert.Empty(target.FailoverPartner);
    }

    [Theory]
    [InlineData(@".\SQLEXPRESS", SetupMode.Full, 15, 0)]
    [InlineData(@"localhost\SQLEXPRESS", SetupMode.Full, 15, 0)]
    [InlineData(@"(local)", SetupMode.Full, 15, 0)]
    [InlineData(@".\SQLEXPRESS", SetupMode.AppOnly, 5, 2)]
    [InlineData(@"warehouse\SQLEXPRESS", SetupMode.Full, 5, 2)]
    public void Configured_probe_preserves_target_auth_and_tls(string server, SetupMode mode, int timeout, int retries)
    {
        var original = new SqlConnectionStringBuilder
        {
            DataSource = server, InitialCatalog = "InventoryQA", UserID = "qa",
            IntegratedSecurity = false, TrustServerCertificate = false,
            Encrypt = SqlConnectionEncryptOption.Mandatory, ConnectRetryCount = 2
        };
        var result = SqlSetupProbe.CreateConnectionTestTarget(original.ConnectionString, mode);
        original.ConnectTimeout = timeout;
        original.ConnectRetryCount = retries;
        Assert.True(original.EquivalentTo(result));
    }

    [Theory]
    [InlineData("detect-sql")]
    [InlineData("test-connection")]
    public async Task Canceled_probe_stops_before_registry_or_config_and_is_not_reported_as_connection_failure(string command)
    {
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        string[] args = command == "detect-sql"
            ? [command, "--instance", @".\SQLEXPRESS"]
            : [command, "--config", "unused.json", "--mode", "full"];
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            SetupCommands.CreateDefault().ExecuteAsync(args, canceled.Token));
    }

    [Fact]
    public async Task Detection_still_rejects_nonlocal_instance_before_open()
    {
        var result = await new SqlSetupProbe().DetectSqlAsync(@"warehouse\SQLEXPRESS", CancellationToken.None);
        Assert.Equal(SetupExitCode.SqlInstanceNotFound, result.ExitCode);
    }
}
