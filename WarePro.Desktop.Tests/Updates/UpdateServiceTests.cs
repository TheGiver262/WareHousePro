using System.Net.Http;
using System.Security.Cryptography;
using QuanLyHangHoa.Updates;

namespace QuanLyHangHoa.Tests.Updates;

public class UpdateServiceTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(), "WarePro.Update.Tests", Guid.NewGuid().ToString("N"));

    [Theory]
    [InlineData("1.2.0", "1.1.9", 1)]
    [InlineData("1.0.0", "1.0.0", 0)]
    [InlineData("1.0.0-beta.2", "1.0.0-beta.10", -1)]
    [InlineData("1.0.0", "1.0.0-rc.1", 1)]
    public void Semantic_version_comparison_handles_prerelease_identifiers(
        string left,
        string right,
        int expectedSign)
    {
        var comparison = SemanticVersion.Parse(left).CompareTo(SemanticVersion.Parse(right));

        Assert.Equal(expectedSign, Math.Sign(comparison));
    }

    [Fact]
    public async Task Check_returns_only_a_newer_stable_compatible_release()
    {
        var release = CreateRelease("1.1.0");
        var service = CreateService(new FakeReleaseClient(release));

        var result = await service.CheckAsync("1.0.0", currentSchemaVersion: 5, manual: true, CancellationToken.None);

        Assert.Equal(UpdateCheckStatus.UpdateAvailable, result.Status);
        Assert.Equal("1.1.0", result.Candidate!.Version.ToString());
        Assert.False(result.Candidate.Mandatory);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task Check_rejects_draft_and_prerelease_releases(bool draft, bool prerelease)
    {
        var release = CreateRelease("1.1.0") with { Draft = draft, Prerelease = prerelease };
        var service = CreateService(new FakeReleaseClient(release));

        var result = await service.CheckAsync("1.0.0", 5, manual: true, CancellationToken.None);

        Assert.Equal(UpdateCheckStatus.InvalidRelease, result.Status);
    }

    [Theory]
    [InlineData("1.1.0-beta.1", "1.0.0")]
    [InlineData("1.1.0", "1.0.0-beta.1")]
    [InlineData("1.1.0", "1.2.0")]
    public async Task Stable_channel_rejects_prerelease_versions_or_impossible_minimum(string version,string minimum)
    {
        var release = CreateRelease(version);
        release.Manifest.MinimumClientVersion=minimum;
        var service = CreateService(new FakeReleaseClient(release));
        Assert.Equal(UpdateCheckStatus.InvalidRelease,(await service.CheckAsync("1.0.0",5,true,default)).Status);
    }

    [Fact]
    public async Task Automatic_check_runs_at_most_once_per_24_hours_but_manual_check_always_runs()
    {
        var client = new FakeReleaseClient(CreateRelease("1.1.0"));
        var state = new FakeUpdateStateStore
        {
            State = new UpdateState { AutomaticUpdatesEnabled = true, LastAutomaticCheckUtc = new DateTimeOffset(2026, 7, 16, 2, 0, 0, TimeSpan.Zero) }
        };
        var service = CreateService(client, state, utcNow: new DateTimeOffset(2026, 7, 16, 3, 0, 0, TimeSpan.Zero));

        var automatic = await service.CheckAsync("1.0.0", 5, manual: false, CancellationToken.None);
        var manual = await service.CheckAsync("1.0.0", 5, manual: true, CancellationToken.None);

        Assert.Equal(UpdateCheckStatus.Skipped, automatic.Status);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable, manual.Status);
        Assert.Equal(1, client.GetLatestCount);
    }

    [Fact]
    public async Task Successful_automatic_check_is_throttled_across_service_restarts()
    {
        var at = new DateTimeOffset(2026,7,16,2,0,0,TimeSpan.Zero);
        var state = new FakeUpdateStateStore { State = new UpdateState { AutomaticUpdatesEnabled = true } };
        var client = new FakeReleaseClient(CreateRelease("1.1.0"));
        Assert.Equal(UpdateCheckStatus.UpdateAvailable,(await CreateService(client,state,utcNow:at).CheckAsync("1.0.0",5,false,default)).Status);
        Assert.Equal(UpdateCheckStatus.Skipped,(await CreateService(client,state,utcNow:at.AddHours(1)).CheckAsync("1.0.0",5,false,default)).Status);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable,(await CreateService(client,state,utcNow:at.AddHours(25)).CheckAsync("1.0.0",5,false,default)).Status);
        Assert.Equal(2,client.GetLatestCount);
    }

    [Fact]
    public async Task Offline_check_does_not_fail_the_compatible_application()
    {
        var service = CreateService(new FakeReleaseClient(new HttpRequestException("offline")), new FakeUpdateStateStore { State = new UpdateState { AutomaticUpdatesEnabled = true } });

        var result = await service.CheckAsync("1.0.0", 5, manual: false, CancellationToken.None);

        Assert.Equal(UpdateCheckStatus.Offline, result.Status);
        Assert.Null(result.Candidate);
    }

    [Fact]
    public async Task Download_renames_partial_only_after_all_integrity_gates_pass()
    {
        var bytes = "signed installer bytes"u8.ToArray();
        var release = CreateRelease("1.1.0", bytes);
        var client = new FakeReleaseClient(release, bytes);
        var service = CreateService(client);
        var candidate = (await service.CheckAsync("1.0.0", 5, true, CancellationToken.None)).Candidate!;

        var package = await service.DownloadAndPrepareAsync(candidate, _directory, CancellationToken.None);

        Assert.Equal(Path.Combine(_directory, "WarePro-Setup-1.1.0.exe"), package.InstallerPath);
        Assert.True(File.Exists(package.InstallerPath));
        Assert.False(File.Exists(package.InstallerPath + ".partial"));
    }

    [Fact]
    public async Task Download_hash_mismatch_blocks_package_and_removes_partial_file()
    {
        var bytes = "tampered"u8.ToArray();
        var release = CreateRelease("1.1.0", "expected"u8.ToArray());
        var service = CreateService(new FakeReleaseClient(release, bytes));
        var candidate = (await service.CheckAsync("1.0.0", 5, true, CancellationToken.None)).Candidate!;

        var error = await Assert.ThrowsAsync<UpdateSecurityException>(() =>
            service.DownloadAndPrepareAsync(candidate, _directory, CancellationToken.None));

        Assert.Equal("UPD-HASH-MISMATCH", error.Code);
        Assert.Empty(Directory.GetFiles(_directory, "*.partial"));
    }

    [Theory]
    [InlineData(false, true, true, "UPD-SIGNATURE-INVALID")]
    [InlineData(true, false, true, "UPD-CHAIN-INVALID")]
    [InlineData(true, true, false, "UPD-TIMESTAMP-INVALID")]
    public async Task Authenticode_gate_blocks_invalid_signature_chain_or_timestamp(
        bool signatureValid,
        bool chainValid,
        bool timestampValid,
        string expectedCode)
    {
        var bytes = "installer"u8.ToArray();
        var release = CreateRelease("1.1.0", bytes);
        var verifier = new FakeAuthenticodeVerifier(new(
            signatureValid,
            chainValid,
            timestampValid,
            "AABBCC"));
        var service = CreateService(new FakeReleaseClient(release, bytes), verifier: verifier);
        var candidate = (await service.CheckAsync("1.0.0", 5, true, CancellationToken.None)).Candidate!;

        var error = await Assert.ThrowsAsync<UpdateSecurityException>(() =>
            service.DownloadAndPrepareAsync(candidate, _directory, CancellationToken.None));

        Assert.Equal(expectedCode, error.Code);
    }

    [Fact]
    public async Task Publisher_mismatch_and_schema_or_version_mismatch_are_rejected()
    {
        var bytes = "installer"u8.ToArray();
        var release = CreateRelease("1.1.0",bytes);
        var verifier = new FakeAuthenticodeVerifier(new(true,true,true,"DIFFERENT"));
        var service=CreateService(new FakeReleaseClient(release,bytes), verifier:verifier);
        Assert.Equal(UpdateCheckStatus.InvalidRelease,(await service.CheckAsync("1.0.0",99,true,default)).Status);
        Assert.Equal(UpdateCheckStatus.NoUpdate,(await service.CheckAsync("1.2.0",5,true,default)).Status);
        var candidate=(await service.CheckAsync("1.0.0",5,true,default)).Candidate!;
        var error=await Assert.ThrowsAsync<UpdateSecurityException>(()=>service.DownloadAndPrepareAsync(candidate,_directory,default));
        Assert.Equal("UPD-PUBLISHER-MISMATCH",error.Code);
    }

    [Fact]
    public async Task Cancellation_removes_the_partial_download()
    {
        var bytes = "installer"u8.ToArray();
        var release = CreateRelease("1.1.0", bytes);
        var client = new FakeReleaseClient(release, cancellationAfterWrite: true);
        var service = CreateService(client);
        var candidate = (await service.CheckAsync("1.0.0", 5, true, CancellationToken.None)).Candidate!;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            service.DownloadAndPrepareAsync(candidate, _directory, new CancellationToken(canceled: false)));

        Assert.Empty(Directory.GetFiles(_directory, "*.partial"));
    }

    [Fact]
    public async Task Revoked_or_changed_cache_is_not_launched_and_can_be_downloaded_again()
    {
        var bytes = "installer QA"u8.ToArray();
        var release = CreateRelease("1.1.0", bytes);
        var client = new FakeReleaseClient(release, bytes);
        var launcher = new FakeInstallerLauncher();
        var service = CreateService(client, launcher: launcher);
        var package = await service.DownloadAndPrepareAsync(new UpdateCandidate(release, false), _directory, default);
        await File.WriteAllBytesAsync(package.InstallerPath, "installer XX"u8.ToArray());
        Assert.Throws<UpdateSecurityException>(() => service.LaunchPreparedInstaller(package, Path.Combine(_directory,"update.log")));
        Assert.Equal(string.Empty,launcher.FileName);
        var repaired = await service.DownloadAndPrepareAsync(new UpdateCandidate(release, false), _directory, default);
        service.LaunchPreparedInstaller(repaired,Path.Combine(_directory,"update.log"));
        Assert.Equal(repaired.InstallerPath, launcher.FileName);
    }

    [Fact]
    public async Task Off_prevents_service_automatic_check_and_offline_does_not_consume_successful_interval()
    {
        var state = new FakeUpdateStateStore();
        var client = new FakeReleaseClient(CreateRelease("1.1.0"));
        var service = CreateService(client, state);
        Assert.Equal(UpdateCheckStatus.Skipped,(await service.CheckAsync("1.0.0",5,false,default)).Status);
        Assert.Equal(0,client.GetLatestCount);
        state.State.AutomaticUpdatesEnabled = true;
        var offline = CreateService(new FakeReleaseClient(new HttpRequestException("offline")), state);
        Assert.Equal(UpdateCheckStatus.Offline,(await offline.CheckAsync("1.0.0",5,false,default)).Status);
        Assert.Null(state.State.LastAutomaticCheckUtc);
        Assert.Equal(UpdateCheckStatus.UpdateAvailable,(await service.CheckAsync("1.0.0",5,false,default)).Status);
        Assert.NotNull(state.State.LastAutomaticCheckUtc);
    }

    [Fact]
    public async Task Launch_arguments_contain_only_safe_installer_switches_and_log_path()
    {
        var launcher = new FakeInstallerLauncher();
        var bytes = "installer QA"u8.ToArray();
        var release = CreateRelease("1.1.0", bytes);
        var service = CreateService(new FakeReleaseClient(release, bytes), launcher: launcher);
        var package = await service.DownloadAndPrepareAsync(new UpdateCandidate(release, false), _directory, default);
        var installer = Path.Combine(_directory, "WarePro-Setup-1.1.0.exe");
        var log = Path.Combine(_directory, "update.log");

        service.LaunchPreparedInstaller(package, log);

        Assert.Equal(installer, launcher.FileName);
        Assert.Contains("/NOCLOSEAPPLICATIONS", launcher.Arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("/CLOSEAPPLICATIONS", launcher.Arguments, StringComparison.Ordinal);
        Assert.Contains("/NORESTART", launcher.Arguments, StringComparison.Ordinal);
        Assert.Contains("/WAREPROMODE=upgrade", launcher.Arguments, StringComparison.Ordinal);
        Assert.Contains("/TYPE=client", launcher.Arguments, StringComparison.Ordinal);
        Assert.Contains(log, launcher.Arguments, StringComparison.Ordinal);
        Assert.DoesNotContain("password", launcher.Arguments, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("connection", launcher.Arguments, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", launcher.Arguments, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static UpdateRelease CreateRelease(string version, byte[]? bytes = null)
    {
        bytes ??= "installer"u8.ToArray();
        return new UpdateRelease(
            SemanticVersion.Parse(version),
            Draft: false,
            Prerelease: false,
            new Uri("https://example.test/WarePro-Setup.exe"),
            bytes.LongLength,
            new UpdateManifest
            {
                SchemaVersion = 1,
                Version = version,
                MinimumClientVersion = "1.0.0",
                MinimumSchemaVersion = 5,
                MaximumSchemaVersion = 5,
                InstallerAssetName = "WarePro-Setup.exe",
                InstallerSize = bytes.LongLength,
                Sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                Mandatory = false
            });
    }

    private static UpdateService CreateService(
        IReleaseClient client,
        IUpdateStateStore? state = null,
        IAuthenticodeVerifier? verifier = null,
        IInstallerLauncher? launcher = null,
        DateTimeOffset? utcNow = null) =>
        new(
            client,
            state ?? new FakeUpdateStateStore(),
            verifier ?? new FakeAuthenticodeVerifier(new(true, true, true, "AABBCC")),
            launcher ?? new FakeInstallerLauncher(),
            expectedPublisherThumbprint: "AABBCC",
            () => utcNow ?? new DateTimeOffset(2026, 7, 16, 3, 0, 0, TimeSpan.Zero));

    private sealed class FakeReleaseClient : IReleaseClient
    {
        private readonly UpdateRelease? _release;
        private readonly Exception? _failure;
        private readonly byte[] _download;
        private readonly bool _cancellationAfterWrite;

        public FakeReleaseClient(UpdateRelease release, byte[]? download = null, bool cancellationAfterWrite = false)
        {
            _release = release;
            _download = download ?? "installer"u8.ToArray();
            _cancellationAfterWrite = cancellationAfterWrite;
        }

        public FakeReleaseClient(Exception failure)
        {
            _failure = failure;
            _download = [];
        }

        public int GetLatestCount { get; private set; }

        public Task<UpdateRelease?> GetLatestAsync(CancellationToken cancellationToken)
        {
            GetLatestCount++;
            return _failure is null
                ? Task.FromResult(_release)
                : Task.FromException<UpdateRelease?>(_failure);
        }

        public async Task DownloadInstallerAsync(
            UpdateRelease release,
            string destinationPath,
            CancellationToken cancellationToken)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destinationPath)!);
            await File.WriteAllBytesAsync(destinationPath, _download, cancellationToken);
            if (_cancellationAfterWrite)
            {
                throw new OperationCanceledException(cancellationToken);
            }
        }
    }

    private sealed class FakeUpdateStateStore : IUpdateStateStore
    {
        public UpdateState State { get; set; } = new();
        public UpdateState Load() => State;
        public void Save(UpdateState state) => State = state;
    }

    private sealed class FakeAuthenticodeVerifier(AuthenticodeVerificationResult result) : IAuthenticodeVerifier
    {
        public AuthenticodeVerificationResult Verify(string filePath) => result;
    }

    private sealed class FakeInstallerLauncher : IInstallerLauncher
    {
        public string FileName { get; private set; } = string.Empty;
        public string Arguments { get; private set; } = string.Empty;

        public void Launch(string fileName, string arguments)
        {
            FileName = fileName;
            Arguments = arguments;
        }
    }
}
