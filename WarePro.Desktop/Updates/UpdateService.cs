using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace QuanLyHangHoa.Updates;

public sealed class UpdateSecurityException : Exception
{
    public UpdateSecurityException(string code, string message) : base($"{code}: {message}") => Code = code;
    public string Code { get; }
}
public interface IInstallerLauncher { void Launch(string fileName, string arguments); }
public sealed class ProcessInstallerLauncher : IInstallerLauncher
{
    public void Launch(string fileName, string arguments)
    {
        using var launched = Process.Start(new ProcessStartInfo
        {
            FileName = fileName, Arguments = arguments, UseShellExecute = true, Verb = "runas"
        }) ?? throw new InvalidOperationException("Installer process could not be started.");
    }
}

/// <summary>Authorizes a signed stable release for this installed client; revalidates raw envelope and exact asset at each boundary.</summary>
public sealed class UpdateService
{
    private readonly TimeSpan _automaticCheckInterval;
    private readonly IReleaseClient _releaseClient;
    private readonly IUpdateStateStore _stateStore;
    private readonly IAuthenticodeVerifier _authenticodeVerifier;
    private readonly IInstallerLauncher _installerLauncher;
    private readonly string _expectedPublisherThumbprint, _repository, _installedVersion;
    private readonly int _installedSchemaVersion;
    private readonly ReleaseManifestTrust _manifestTrust;
    private readonly Func<DateTimeOffset> _utcNowProvider;

    private sealed record ApprovedRelease(
        SignedManifestEnvelope Envelope, string Version, string AssetUrl, long Size,
        string InstalledVersion, int InstalledSchema, bool Mandatory);
    private ApprovedRelease? _approved;
    private string? _preparedPath;

    public UpdateService(IReleaseClient releaseClient, IUpdateStateStore stateStore,
        IAuthenticodeVerifier authenticodeVerifier, IInstallerLauncher installerLauncher,
        string expectedPublisherThumbprint, Func<DateTimeOffset> utcNowProvider,
        ReleaseManifestTrust manifestTrust, string repository, string installedVersion, int installedSchemaVersion, int checkIntervalHours = 24)
    {
        _releaseClient = releaseClient ?? throw new ArgumentNullException(nameof(releaseClient));
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _authenticodeVerifier = authenticodeVerifier ?? throw new ArgumentNullException(nameof(authenticodeVerifier));
        _installerLauncher = installerLauncher ?? throw new ArgumentNullException(nameof(installerLauncher));
        _expectedPublisherThumbprint = NormalizeThumbprint(expectedPublisherThumbprint);
        _utcNowProvider = utcNowProvider ?? throw new ArgumentNullException(nameof(utcNowProvider));
        _manifestTrust = manifestTrust ?? throw new ArgumentNullException(nameof(manifestTrust));
        _repository = repository ?? string.Empty;
        _installedVersion = installedVersion;
        _installedSchemaVersion = installedSchemaVersion;
        _automaticCheckInterval = TimeSpan.FromHours(Math.Clamp(checkIntervalHours, 1, 168));
    }

    public async Task<UpdateCheckResult> CheckAsync(string currentVersion, int currentSchemaVersion,
        bool manual, CancellationToken cancellationToken)
    {
        // Installed identity is captured from app assembly/schema at construction, never mutable candidate data.
        if (!string.Equals(currentVersion, _installedVersion, StringComparison.Ordinal) || currentSchemaVersion != _installedSchemaVersion)
            return Reject("UPD-RELEASE-INVALID");
        var now = _utcNowProvider().ToUniversalTime();
        if (!manual)
        {
            var state = _stateStore.Load();
            if (!state.AutomaticUpdatesEnabled || (state.LastAutomaticCheckUtc is { } last &&
                now >= last.ToUniversalTime() && now - last.ToUniversalTime() < _automaticCheckInterval))
                return new UpdateCheckResult(UpdateCheckStatus.Skipped);
        }
        if (!GitHubReleaseClient.IsValidRepository(_repository)) return Reject("UPD-ASSET-URL");
        if (!_manifestTrust.HasTrustedKey) return Reject("UPD-MANIFEST-KEY");
        UpdateRelease? release;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try { release = await _releaseClient.GetLatestAsync(timeout.Token); }
        catch (UpdateSecurityException ex) { return Reject(ex.Code); }
        catch (FormatException) { return Reject("UPD-RELEASE-INVALID"); }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        { return new UpdateCheckResult(UpdateCheckStatus.Offline, ErrorCode: "UPD-OFFLINE"); }
        catch (HttpRequestException ex) when (ex.StatusCode.HasValue)
        { return Reject("UPD-RELEASE-INVALID"); }
        catch (HttpRequestException)
        { return new UpdateCheckResult(UpdateCheckStatus.Offline, ErrorCode: "UPD-OFFLINE"); }
        catch (IOException)
        { return new UpdateCheckResult(UpdateCheckStatus.Offline, ErrorCode: "UPD-OFFLINE"); }

        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            if (!manual) _stateStore.Change(state => state.LastAutomaticCheckUtc = now);
            if (release is null) return Reject("UPD-RELEASE-INVALID");
            var manifest = AuthenticateRelease(release, currentSchemaVersion);
            var installed = SemanticVersion.Parse(currentVersion);
            var signed = SemanticVersion.Parse(manifest.Version);
            var minimum = SemanticVersion.Parse(manifest.MinimumClientVersion);

            if (manifest.PublishedAtUtc > now.AddMinutes(10)) return Reject("UPD-MANIFEST-INVALID");
            var manifestHash = release.SignedManifest!.ManifestSha256;
            // Local high-water mark is best-effort across sessions; a local account can delete its own
            // preference file. Authentic signature and version > installed are independent mandatory gates.
            if (ConflictsWithHighest(manifest.Version, manifestHash, _stateStore.Load())) return Reject("UPD-RELEASE-REPLAY");
            if (signed.CompareTo(installed) <= 0)
            {
                ClearApproval();
                return new UpdateCheckResult(UpdateCheckStatus.NoUpdate);
            }
            _stateStore.Change(state =>
            {
                if (ConflictsWithHighest(manifest.Version, manifestHash, state))
                    throw new UpdateSecurityException("UPD-RELEASE-REPLAY", "An older or changed release was returned.");
                state.HighestVerifiedVersion = manifest.Version;
                state.HighestVerifiedManifestSha256 = manifestHash;
            });

            var mandatory = manifest.Mandatory || installed.CompareTo(minimum) < 0;
            var next = new ApprovedRelease(release.SignedManifest!, manifest.Version,
                release.InstallerUri.OriginalString, manifest.InstallerSize, currentVersion, currentSchemaVersion, mandatory);
            if (_approved is null || !Matches(_approved, next)) _preparedPath = null;
            _approved = next;
            return new UpdateCheckResult(UpdateCheckStatus.UpdateAvailable, new UpdateCandidate(release with { Manifest = manifest }, mandatory));
        }
        catch (UpdateSecurityException ex) { return Reject(ex.Code); }
        catch (Exception ex) when (ex is FormatException or ArgumentException or IOException or UnauthorizedAccessException)
        { return Reject("UPD-RELEASE-INVALID"); }
    }

    private static bool ConflictsWithHighest(string version, string manifestHash, UpdateState state)
    {
        if (string.IsNullOrEmpty(state.HighestVerifiedVersion)) return false;
        try
        {
            var prior = SemanticVersion.Parse(state.HighestVerifiedVersion);
            if (prior.Prerelease.Count != 0 || prior.ToString() != state.HighestVerifiedVersion) return false;
            var compare = SemanticVersion.Parse(version).CompareTo(prior);
            return compare < 0 || (compare == 0 && !string.IsNullOrEmpty(state.HighestVerifiedManifestSha256) &&
                !string.Equals(state.HighestVerifiedManifestSha256, manifestHash, StringComparison.OrdinalIgnoreCase));
        }
        catch (FormatException) { return false; }
    }
    private static bool Matches(ApprovedRelease a, ApprovedRelease b) =>
        a.Envelope.ContentEquals(b.Envelope) && a.Version == b.Version && a.AssetUrl == b.AssetUrl &&
        a.Size == b.Size && a.InstalledVersion == b.InstalledVersion && a.InstalledSchema == b.InstalledSchema &&
        a.Mandatory == b.Mandatory;

    private void ClearApproval() { _approved = null; _preparedPath = null; }
    private UpdateCheckResult Reject(string code)
    {
        ClearApproval();
        return new UpdateCheckResult(UpdateCheckStatus.InvalidRelease, ErrorCode: code);
    }

    private UpdateManifest AuthenticateRelease(UpdateRelease release, int schemaVersion)
    {
        var manifest = _manifestTrust.VerifyAndParse(release.SignedManifest);
        if (release.Manifest != manifest || release.Draft || release.Prerelease ||
            release.Version.ToString() != manifest.Version || release.InstallerSize != manifest.InstallerSize ||
            schemaVersion < manifest.MinimumSchemaVersion || schemaVersion > manifest.MaximumSchemaVersion ||
            !GitHubReleaseClient.IsExpectedAssetUri(release.InstallerUri, _repository, manifest.Version, GitHubReleaseClient.InstallerAssetName))
            throw new UpdateSecurityException("UPD-RELEASE-INVALID", "Release metadata differs from authenticated manifest or local schema.");
        return manifest;
    }

    private UpdateManifest RequireCandidate(UpdateCandidate candidate, ApprovedRelease approval)
    {
        var release = candidate.Release;
        var manifest = AuthenticateRelease(release, approval.InstalledSchema);
        if (!approval.Envelope.ContentEquals(release.SignedManifest) ||
            approval.Version != manifest.Version || approval.Size != manifest.InstallerSize ||
            approval.AssetUrl != release.InstallerUri.OriginalString || candidate.Mandatory != approval.Mandatory ||
            SemanticVersion.Parse(manifest.Version).CompareTo(SemanticVersion.Parse(approval.InstalledVersion)) <= 0 ||
            ConflictsWithHighest(manifest.Version, approval.Envelope.ManifestSha256, _stateStore.Load()))
            throw new UpdateSecurityException("UPD-RELEASE-REPLAY", "Candidate is not the current authenticated update.");
        return manifest;
    }

    public async Task<PreparedUpdate> DownloadAndPrepareAsync(UpdateCandidate candidate, string downloadDirectory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var approval = _approved ?? throw new UpdateSecurityException("UPD-RELEASE-INVALID", "Check for an authenticated update first.");
        var manifest = RequireCandidate(candidate, approval); // before even creating a directory or downloading
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var token = timeout.Token;
        token.ThrowIfCancellationRequested();
        var version = manifest.Version;
        downloadDirectory = Path.GetFullPath(downloadDirectory);
        Directory.CreateDirectory(downloadDirectory);
        var finalPath = Path.Combine(downloadDirectory, $"WarePro-Setup-{version}.exe");
        var partialPath = finalPath + "." + Guid.NewGuid().ToString("N") + ".partial";
        _preparedPath = null;
        bool cachedOk = false;
        if (File.Exists(finalPath))
        {
            try { await VerifyAssetAsync(finalPath, manifest, token); cachedOk = true; }
            catch (Exception ex) when (ex is IOException or UpdateSecurityException) { }
        }
        if (!cachedOk)
        {
            if (File.Exists(partialPath)) throw new UpdateSecurityException("UPD-RELEASE-INVALID", "Unexpected staging file.");
            try
            {
                await _releaseClient.DownloadInstallerAsync(candidate.Release with { Manifest = manifest }, partialPath, token);
                token.ThrowIfCancellationRequested();
                await VerifyAssetAsync(partialPath, manifest, token);
                token.ThrowIfCancellationRequested();
                // No stale candidate can create a prepared installer after another successful check.
                if (_approved is null || !Matches(_approved, approval))
                    throw new UpdateSecurityException("UPD-RELEASE-REPLAY", "Release authorization changed during download.");
                RequireCandidate(candidate, approval);
                File.Move(partialPath, finalPath, overwrite: true);
            }
            catch
            {
                // Only remove the random staging file for this attempt.
                if (File.Exists(partialPath)) File.Delete(partialPath);
                throw;
            }
        }
        token.ThrowIfCancellationRequested();
        if (_approved is null || !Matches(_approved, approval))
            throw new UpdateSecurityException("UPD-RELEASE-REPLAY", "Release authorization changed during preparation.");
        RequireCandidate(candidate, approval);
        _preparedPath = finalPath;
        return new PreparedUpdate(version, finalPath, manifest.Sha256, manifest.InstallerSize, approval.Envelope);
    }

    private async Task VerifyAssetAsync(string path, UpdateManifest manifest, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != manifest.InstallerSize)
            throw new UpdateSecurityException("UPD-SIZE-MISMATCH", "Installer size differs from signed manifest.");
        if (!string.Equals(Convert.ToHexString(await SHA256.HashDataAsync(stream, token)),
                manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new UpdateSecurityException("UPD-HASH-MISMATCH", "Installer hash differs from signed manifest.");
        VerifyOptionalPublisherSignature(path);
    }

    public void LaunchPreparedInstaller(PreparedUpdate update, string logPath, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        cancellationToken.ThrowIfCancellationRequested();
        var approval = _approved ?? throw new UpdateSecurityException("UPD-RELEASE-INVALID", "No authenticated release authorization.");
        var manifest = _manifestTrust.VerifyAndParse(update.SignedManifest);
        var path = Path.GetFullPath(update.InstallerPath);
        if (_preparedPath is null || !string.Equals(_preparedPath, path, StringComparison.OrdinalIgnoreCase) ||
            !approval.Envelope.ContentEquals(update.SignedManifest) || approval.Version != manifest.Version ||
            update.Version != manifest.Version || update.VerifiedSha256 != manifest.Sha256 ||
            update.VerifiedSize != manifest.InstallerSize || approval.Size != manifest.InstallerSize ||
            approval.InstalledSchema < manifest.MinimumSchemaVersion || approval.InstalledSchema > manifest.MaximumSchemaVersion ||
            SemanticVersion.Parse(manifest.Version).CompareTo(SemanticVersion.Parse(approval.InstalledVersion)) <= 0 ||
            ConflictsWithHighest(manifest.Version, approval.Envelope.ManifestSha256, _stateStore.Load()))
            throw new UpdateSecurityException("UPD-RELEASE-REPLAY", "Prepared installer is not bound to the authenticated update.");
        var fullLogPath = Path.GetFullPath(logPath);
        if (fullLogPath.Contains('"') || fullLogPath.Any(char.IsControl))
            throw new UpdateSecurityException("UPD-RELEASE-INVALID", "Invalid installer log path.");

        // Keep the exact file read-locked through final digest verification and launcher call.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (stream.Length != manifest.InstallerSize)
            throw new UpdateSecurityException("UPD-SIZE-MISMATCH", "Cached installer size differs from signed manifest.");
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(stream)), manifest.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new UpdateSecurityException("UPD-HASH-MISMATCH", "Cached installer hash differs from signed manifest.");
        VerifyOptionalPublisherSignature(path);
        cancellationToken.ThrowIfCancellationRequested();
        if (_approved is null || !Matches(_approved, approval))
            throw new UpdateSecurityException("UPD-RELEASE-REPLAY", "Release authorization changed before launch.");
        // Does not suppress UAC or force application closure; manual administrator confirmation lives in the view model.
        var arguments = $"/NOCLOSEAPPLICATIONS /NORESTART /WAREPROMODE=upgrade /TYPE=client /LOG=\"{fullLogPath}\"";
        _installerLauncher.Launch(path, arguments);
        ClearApproval();
    }

    private void VerifyOptionalPublisherSignature(string path)
    {
        // When no Authenticode pin is configured, the authenticated manifest and exact SHA/size
        // are still mandatory. Windows may display its ordinary unsigned publisher warning.
        if (string.IsNullOrEmpty(_expectedPublisherThumbprint)) return;
        if (_expectedPublisherThumbprint.Length != 40 || !_expectedPublisherThumbprint.All(Uri.IsHexDigit))
            throw new UpdateSecurityException("UPD-PUBLISHER-MISMATCH", "Configured publisher pin is invalid.");
        var signature = _authenticodeVerifier.Verify(path);
        if (!signature.SignatureValid)
            throw new UpdateSecurityException("UPD-SIGNATURE-INVALID", "Installer signature is invalid.");
        if (!signature.ChainValid)
            throw new UpdateSecurityException("UPD-CHAIN-INVALID", "Installer certificate chain is invalid.");
        if (!signature.TimestampValid)
            throw new UpdateSecurityException("UPD-TIMESTAMP-INVALID", "Installer timestamp is invalid.");
        if (!string.Equals(NormalizeThumbprint(signature.Thumbprint), _expectedPublisherThumbprint, StringComparison.OrdinalIgnoreCase))
            throw new UpdateSecurityException("UPD-PUBLISHER-MISMATCH", "Installer publisher is not trusted.");
    }

    private static string NormalizeThumbprint(string? value) =>
        (value ?? string.Empty).Replace(" ", string.Empty, StringComparison.Ordinal).Trim();
}
