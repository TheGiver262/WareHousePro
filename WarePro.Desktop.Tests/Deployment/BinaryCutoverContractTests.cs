using Xunit;

namespace WarePro.Desktop.Tests.Deployment;

public sealed class BinaryCutoverContractTests
{
    private static string Read(string relative)
    {
        DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "WarePro.sln"))) directory = directory.Parent;
        // Some checkouts retain the original solution filename; locate the exact tracked installer instead.
        directory ??= new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "installer", "WarePro.iss"))) directory = directory.Parent;
        Assert.NotNull(directory);
        return File.ReadAllText(Path.Combine(directory.FullName, relative));
    }

    [Fact]
    public void Upgrade_snapshots_owned_binaries_before_database_and_verifies_before_database_commit()
    {
        var script = Read("installer/WarePro.iss");
        var prepare = script[script.IndexOf("function PrepareToInstall", StringComparison.Ordinal)..script.IndexOf("procedure SaveConfigurationForRestart", StringComparison.Ordinal)];
        var post = script[script.IndexOf("procedure CurStepChanged", StringComparison.Ordinal)..script.IndexOf("procedure DeinitializeSetup", StringComparison.Ordinal)];
        Assert.True(prepare.IndexOf("prepare-binary-cutover", StringComparison.Ordinal) >= 0);
        Assert.True(prepare.IndexOf("prepare-binary-cutover", StringComparison.Ordinal) < prepare.IndexOf("PrepareDatabaseCutover;", StringComparison.Ordinal));
        Assert.True(post.IndexOf("verify-binary-cutover", StringComparison.Ordinal) < post.IndexOf("FinalizeDatabaseCutover", StringComparison.Ordinal));
        Assert.True(post.IndexOf("DatabaseFinalized := True", StringComparison.Ordinal) < post.IndexOf("finalize-binary-cutover", StringComparison.Ordinal));
        Assert.Contains("Source: \"{#PayloadManifest}\"; DestDir: \"{app}\"", script);
        Assert.True(prepare.IndexOf("check-binary-cutover", StringComparison.Ordinal) < prepare.IndexOf("PrepareDatabaseCutover;", StringComparison.Ordinal));
        Assert.Contains("SetupMutex=Global\\WarePro.InstallationTransaction", script);
        Assert.Contains("CreateWareProInstallMutex", script);
        Assert.Contains("procedure DeinitializeUninstall", script);
        Assert.Contains("if Result and BinaryRecoveryPendingForUninstall then", script);
        Assert.Contains("CompareText(FindRec.Name, 'transaction.lock')", script);
    }

    [Fact]
    public void Recovery_uses_immutable_extracted_helper_and_cannot_restore_after_database_finalization()
    {
        var script = Read("installer/WarePro.iss");
        var deinit = script[script.IndexOf("procedure DeinitializeSetup", StringComparison.Ordinal)..script.IndexOf("function NeedRestart", StringComparison.Ordinal)];
        Assert.Contains("{tmp}\\WarePro.SetupHelper.exe", deinit);
        Assert.DoesNotContain("{app}\\Setup\\WarePro.SetupHelper.exe", deinit);
        Assert.Contains("BinaryPrepared and not BinaryCommitted and not DatabaseFinalized", deinit);
        Assert.True(deinit.IndexOf("RollbackDatabaseCutover", StringComparison.Ordinal) < deinit.IndexOf("rollback-binary-cutover", StringComparison.Ordinal));
        var helper = Read("WarePro.SetupHelper/SetupCommands.cs");
        Assert.Contains("requireNotFinalized: true", helper);
        Assert.Contains("Matching database cutover already finalized; old binaries must not be restored.", helper);
        Assert.Contains("rollback-database-bound", script);
        Assert.Contains("Database rollback did not restore exact prior metadata and writable access.", helper);
        Assert.Contains("AssertDatabaseFinalizedForBinaryAsync", helper);
    }
}
