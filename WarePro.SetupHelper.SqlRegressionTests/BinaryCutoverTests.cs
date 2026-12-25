using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using WarePro.SetupHelper;
using Xunit;

namespace WarePro.SetupHelper.SqlRegressionTests;

public sealed class BinaryCutoverTests : IDisposable
{
    private readonly string workspace = Path.Combine(Path.GetTempPath(), "WarePro-BinaryCutover-Test-" + Guid.NewGuid().ToString("N"));
    private string App => Path.Combine(workspace, "app");
    private string Recovery => Path.Combine(workspace, "recovery");
    private string Manifest => Path.Combine(workspace, "incoming.json");
    private string OriginalManifest => Path.Combine(App, BinaryCutover.ManifestFile);
    private readonly string[] required = ["WarePro.exe", "WarePro.Core.dll", "WarePro.deps.json", "WarePro.runtimeconfig.json", "Setup/WarePro.SetupHelper.exe"];
    private readonly Dictionary<string, string> old = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> incoming = new(StringComparer.OrdinalIgnoreCase);
    private readonly JsonSerializerOptions json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };
    public BinaryCutoverTests()
    {
        Directory.CreateDirectory(App);
        foreach (var p in required) { old[p] = "old-" + p; incoming[p] = "new-" + p; }
        foreach (var i in Enumerable.Range(0, 256)) { var p = $"runtime-{i:D3}.dll"; old[p] = "old-runtime-" + i; incoming[p] = "new-runtime-" + i; }
        old["legacy-owned.dll"] = "owned-old"; old["legacy-modified.dll"] = "original-owned";
        incoming["new-dir/new-file.dll"] = "exact-new";
        foreach (var p in old) Write(p.Key, p.Value);
        Write("unins000.exe", "old-uninstaller"); Write("unins000.dat", "old-uninstall-data");
        Write("unmanaged/user-note.txt", "user-owned-notes");
        WriteManifest(OriginalManifest, "1.2.0", old);
        Write("legacy-modified.dll", "modified by user");
        WriteManifest(Manifest, "1.3.0", incoming);
    }
    private BinaryCutover Cutover() => new(App, Recovery, "1.3.0");
    private string PathFor(string p) => Path.Combine(App, p.Replace('/', Path.DirectorySeparatorChar));
    private void Write(string p, string s) { var f = PathFor(p); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllText(f, s, new UTF8Encoding(false)); }
    private string Read(string p) => File.ReadAllText(PathFor(p));
    private static string Hash(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    private void WriteManifest(string path, string version, Dictionary<string, string> map) => File.WriteAllText(path,
        JsonSerializer.Serialize(new BinaryCutover.PayloadManifest(1, version, map.Select(x => new BinaryCutover.PayloadFile(x.Key, Encoding.UTF8.GetByteCount(x.Value), Hash(x.Value))).ToArray()), json), new UTF8Encoding(false));
    private void InstallIncoming(string? skip = null)
    {
        foreach (var p in incoming.Where(x => x.Key != skip)) Write(p.Key, p.Value);
        File.Copy(Manifest, OriginalManifest, overwrite: true);
        Write("unins000.exe", "new-uninstaller"); File.Delete(PathFor("unins000.dat")); Write("unins000.msg", "new-uninstaller-message");
    }
    private Dictionary<string, string> Tree() => Directory.GetFiles(App, "*", SearchOption.AllDirectories).ToDictionary(x => Path.GetRelativePath(App, x).Replace('\\', '/'), x => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(x))), StringComparer.OrdinalIgnoreCase);

    [Fact]
    public void Rollback_restores_all_runtime_files_uninstaller_and_unmanaged_sentinel_with_read_shared_lock()
    {
        var before = Tree();
        using (var held = new FileStream(PathFor("WarePro.Core.dll"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var tx = Cutover(); tx.Prepare(Manifest);
            InstallIncoming("WarePro.Core.dll");
            Assert.Throws<IOException>(() => Write("WarePro.Core.dll", "cannot replace locked prior core"));
            tx.Rollback(); // Locked unchanged core is verified, never rewritten.
        }
        var after = Tree(); Assert.Equal(before.Count, after.Count);
        Assert.All(before, x => Assert.Equal(x.Value, after[x.Key]));
        Assert.False(File.Exists(Path.Combine(Recovery, "journal.json")));
        Assert.False(Directory.Exists(Path.Combine(Recovery, "backup")));
        Assert.Equal("user-owned-notes", Read("unmanaged/user-note.txt"));
    }

    [Fact]
    public void Verification_removes_only_byte_identical_previously_manifest_owned_stale_files_and_commit_keeps_new()
    {
        var tx = Cutover(); tx.Prepare(Manifest); InstallIncoming(); tx.VerifyInstalled(); tx.FinalizeCommitted();
        Assert.All(incoming, x => Assert.Equal(x.Value, Read(x.Key)));
        Assert.False(File.Exists(PathFor("legacy-owned.dll")));
        Assert.Equal("modified by user", Read("legacy-modified.dll"));
        Assert.Equal("user-owned-notes", Read("unmanaged/user-note.txt"));
        Assert.Equal(File.ReadAllText(Manifest), File.ReadAllText(OriginalManifest));
        Assert.False(File.Exists(Path.Combine(Recovery, "journal.json")));
    }

    [Fact]
    public void Failed_database_after_binary_verification_can_restore_removed_obsolete_files()
    {
        var before = Tree(); var tx = Cutover(); tx.Prepare(Manifest); InstallIncoming(); tx.VerifyInstalled();
        Assert.False(File.Exists(PathFor("legacy-owned.dll"))); tx.Rollback(); var after = Tree();
        Assert.Equal(before.Count, after.Count); Assert.All(before, x => Assert.Equal(x.Value, after[x.Key]));
    }

    [Fact]
    public void Unexpected_changed_target_is_not_overwritten_and_recovery_can_be_retried()
    {
        var tx = Cutover(); tx.Prepare(Manifest); InstallIncoming(); Write("WarePro.Core.dll", "outside change");
        Assert.Throws<IOException>(() => tx.Rollback());
        Assert.Equal("outside change", Read("WarePro.Core.dll"));
        Assert.Equal(incoming["runtime-001.dll"], Read("runtime-001.dll"));
        Assert.True(File.Exists(Path.Combine(Recovery, "journal.json")));
        Assert.Throws<IOException>(() => tx.Prepare(Manifest));
        Write("WarePro.Core.dll", incoming["WarePro.Core.dll"]); tx.Rollback();
        Assert.Equal(old["WarePro.Core.dll"], Read("WarePro.Core.dll"));
    }

    [Fact]
    public void Corrupt_backup_blocks_all_restore_writes_and_keeps_journal()
    {
        var tx = Cutover(); tx.Prepare(Manifest); InstallIncoming();
        File.WriteAllText(Path.Combine(Recovery, "backup", "WarePro.exe"), "corrupt");
        Assert.Throws<IOException>(() => tx.Rollback());
        Assert.Equal(incoming["WarePro.exe"], Read("WarePro.exe"));
        Assert.True(File.Exists(Path.Combine(Recovery, "journal.json")));
    }

    [Fact]
    public void Write_exclusive_lock_after_prepare_preserves_journal_if_restore_fails()
    {
        var tx = Cutover(); tx.Prepare(Manifest); InstallIncoming();
        using (var held = new FileStream(PathFor("runtime-100.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Throws<IOException>(() => tx.Rollback());
        Assert.True(File.Exists(Path.Combine(Recovery, "journal.json")));
        tx.Rollback(); Assert.Equal(old["runtime-100.dll"], Read("runtime-100.dll"));
    }

    [Fact]
    public void Unknown_existing_candidate_destination_is_never_overwritten()
    {
        Write("new-dir/new-file.dll", "unmanaged user file at a new candidate path");
        Assert.Throws<IOException>(() => Cutover().Prepare(Manifest));
        Assert.Equal("unmanaged user file at a new candidate path", Read("new-dir/new-file.dll"));
        Assert.False(Directory.Exists(Recovery));
    }

    [Fact]
    public void Reparse_point_under_target_is_rejected_without_touching_link_destination()
    {
        var outside = Path.Combine(workspace, "outside"); Directory.CreateDirectory(outside);
        File.WriteAllText(Path.Combine(outside, "sentinel.txt"), "unchanged");
        var link = PathFor("new-dir");
        var si = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /J \"{link}\" \"{outside}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = System.Diagnostics.Process.Start(si)!; process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        try
        {
            Assert.True((File.GetAttributes(link) & FileAttributes.ReparsePoint) != 0);
            Assert.Throws<IOException>(() => Cutover().Prepare(Manifest));
            Assert.Equal("unchanged", File.ReadAllText(Path.Combine(outside, "sentinel.txt")));
            Assert.False(File.Exists(Path.Combine(outside, "new-file.dll")));
        }
        finally { Directory.Delete(link, false); }
    }

    [Fact]
    public void Hardlinked_application_file_is_rejected_before_elevated_overwrite()
    {
        var external = Path.Combine(workspace, "external.dll");
        File.WriteAllText(external, old["WarePro.Core.dll"], new UTF8Encoding(false));
        var target = PathFor("WarePro.Core.dll"); File.Delete(target);
        var si = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c mklink /H \"{target}\" \"{external}\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = System.Diagnostics.Process.Start(si)!; process.WaitForExit(); Assert.Equal(0, process.ExitCode);
        Assert.Throws<IOException>(() => Cutover().Prepare(Manifest));
        Assert.Equal(old["WarePro.Core.dll"], File.ReadAllText(external)); Assert.False(Directory.Exists(Recovery));
    }

    [Fact]
    public void Ordinary_setup_detects_prepared_recovery_even_if_app_is_absent()
    {
        var tx = Cutover(); tx.CheckNoPendingRecovery(); tx.Prepare(Manifest);
        Assert.Throws<IOException>(() => tx.CheckNoPendingRecovery());
        // Simulate a missing app after interrupted installation, without deleting the journal.
        File.Delete(PathFor("WarePro.exe")); Assert.Throws<IOException>(() => tx.CheckNoPendingRecovery());
        tx.Rollback(); tx.CheckNoPendingRecovery(); Assert.Equal(old["WarePro.exe"], Read("WarePro.exe"));
    }

    [Theory]
    [InlineData("1.2.0")]
    [InlineData("1.1.0")]
    public void Same_version_repair_and_downgrade_are_rejected_before_backup(string version)
    {
        WriteManifest(Manifest, version, incoming);
        var error = Assert.Throws<IOException>(() => new BinaryCutover(App, Recovery, version).Prepare(Manifest));
        Assert.Contains("Same-version repair and downgrade", error.Message);
        Assert.False(Directory.Exists(Recovery));
    }

    [Fact]
    public async Task Bound_database_failure_retains_files_and_holds_transaction_lock_during_proof()
    {
        var tx = Cutover(); var prior = new BinaryDatabaseState("QA", "Synthetic", 12, "1.2.0", "1.2.0", "ONLINE", "MULTI_USER", false);
        tx.Prepare(Manifest, prior); InstallIncoming();
        var denied = await tx.BoundDatabaseOperationAsync("rollback-binary-cutover", async state =>
        {
            Assert.Equal(prior, state);
            Assert.Throws<IOException>(() => tx.Rollback()); // independent helper cannot acquire the transaction lock.
            await Task.Yield();
            return new SetupProbeResult(SetupExitCode.ValidationFailed, "DB not safe to rollback");
        });
        Assert.Equal(SetupExitCode.ValidationFailed, denied.ExitCode);
        Assert.Equal(incoming["WarePro.exe"], Read("WarePro.exe")); Assert.True(File.Exists(Path.Combine(Recovery, "journal.json")));
        var approved = await tx.BoundDatabaseOperationAsync("rollback-binary-cutover", state => Task.FromResult(new SetupProbeResult(SetupExitCode.Success, "Exact DB rollback verified")));
        Assert.Equal(SetupExitCode.Success, approved.ExitCode); Assert.Equal(old["WarePro.exe"], Read("WarePro.exe"));
    }

    [Theory]
    [InlineData("../outside.dll")]
    [InlineData("Setup/../../outside.dll")]
    [InlineData("C:/outside.dll")]
    [InlineData("Setup\\escape.dll")]
    [InlineData("NUL.txt")]
    [InlineData("COM¹.dll")]
    [InlineData("unins000.exe")]
    [InlineData("warepro-payload.json")]
    [InlineData("WAREPRO.EXE")]
    [InlineData("Setup")]
    public void Unsafe_or_duplicate_manifest_is_rejected_before_snapshot(string bad)
    {
        var payload = incoming.Select(x => new BinaryCutover.PayloadFile(x.Key, Encoding.UTF8.GetByteCount(x.Value), Hash(x.Value))).ToList();
        payload.Add(new(bad, 1, Hash("x")));
        File.WriteAllText(Manifest, JsonSerializer.Serialize(new BinaryCutover.PayloadManifest(1, "1.3.0", payload.ToArray()), json));
        Assert.ThrowsAny<IOException>(() => Cutover().Prepare(Manifest));
        Assert.False(Directory.Exists(Recovery)); Assert.Equal(old["WarePro.exe"], Read("WarePro.exe"));
    }

    public void Dispose()
    {
        var parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (workspace.StartsWith(parent, StringComparison.OrdinalIgnoreCase) && Path.GetFileName(workspace).StartsWith("WarePro-BinaryCutover-Test-", StringComparison.Ordinal) && Directory.Exists(workspace)) Directory.Delete(workspace, true);
    }
}
