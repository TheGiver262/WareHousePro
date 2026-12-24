using System;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace QuanLyHangHoa.Updates;

public interface IReleaseClient
{
    Task<UpdateRelease?> GetLatestAsync(CancellationToken cancellationToken);
    Task DownloadInstallerAsync(UpdateRelease release, string destinationPath, CancellationToken cancellationToken);
}

/// <summary>Fetches exact named GitHub assets; metadata alone is never update authorization.</summary>
public sealed class GitHubReleaseClient : IReleaseClient
{
    public const string InstallerAssetName = "WarePro-Setup.exe";
    public const string ManifestAssetName = "warepro-update.json";
    public const string ManifestSignatureAssetName = "warepro-update.json.sig";
    private const int MaxReleaseMetadataBytes = 1024 * 1024;
    private readonly HttpClient _httpClient;
    private readonly string _repository;
    private readonly bool _repositoryValid;
    private readonly ReleaseManifestTrust _trust;

    public GitHubReleaseClient(HttpClient httpClient, string repository, ReleaseManifestTrust? trust = null)
    {
        _httpClient = httpClient ?? throw new ArgumentNullException(nameof(httpClient));
        _repository = repository ?? string.Empty;
        _repositoryValid = IsValidRepository(_repository);
        _trust = trust ?? ReleaseManifestTrust.FromEmbeddedKey();
    }

    public static GitHubReleaseClient CreateDefault(string repository, string appVersion, ReleaseManifestTrust? trust = null)
    {
        // Validate each redirect before transmitting the next request.
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(10) };
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2026-03-10");
        client.DefaultRequestHeaders.UserAgent.ParseAdd($"WarePro/{appVersion}");
        return new GitHubReleaseClient(client, repository, trust);
    }

    internal static bool IsValidRepository(string? repository) =>
        !string.IsNullOrEmpty(repository) &&
        Regex.IsMatch(repository, @"\A[A-Za-z0-9][A-Za-z0-9-]{0,38}/[A-Za-z0-9._-]{1,100}\z", RegexOptions.CultureInvariant) &&
        repository.Split('/')[1] is not ("." or "..");

    internal static bool IsExpectedAssetUri(Uri? uri, string repository, string version, string asset)
    {
        if (uri is null || !uri.IsAbsoluteUri || uri.Scheme != Uri.UriSchemeHttps ||
            uri.Host != "github.com" || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) ||
            !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return false;
        string prefix = $"https://github.com/{repository}/releases/download/";
        string suffix = $"v{version}/{asset}";
        // Match the original spelling to exclude alternate normalization, encoded paths, ports and escapes.
        return uri.OriginalString.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
               uri.OriginalString[prefix.Length..].Equals(suffix, StringComparison.Ordinal);
    }

    public async Task<UpdateRelease?> GetLatestAsync(CancellationToken cancellationToken)
    {
        if (!_repositoryValid) throw new UpdateSecurityException("UPD-ASSET-URL", "Invalid GitHub repository configuration.");
        if (!_trust.HasTrustedKey)
            throw new UpdateSecurityException("UPD-MANIFEST-KEY", "Trusted release public key is unavailable.");
        var endpoint = new Uri($"https://api.github.com/repos/{_repository}/releases/latest");
        using var response = await GetResponseAsync(endpoint, allowAssetRedirects: false, cancellationToken);
        response.EnsureSuccessStatusCode();
        var releaseBytes = await ReadBoundedAsync(response, MaxReleaseMetadataBytes, null, cancellationToken);
        GitHubReleaseDto? release;
        try { release = JsonSerializer.Deserialize<GitHubReleaseDto>(releaseBytes); }
        catch (JsonException) { return null; }
        if (release is null || release.Assets is null || release.Draft != false || release.Prerelease != false) return null;
        var version = SemanticVersion.Parse(release.TagName);
        if (version.Prerelease.Count != 0 || release.TagName != "v" + version) return null;

        var installer = FindAsset(release, InstallerAssetName);
        var manifestAsset = FindAsset(release, ManifestAssetName);
        var signatureAsset = FindAsset(release, ManifestSignatureAssetName);
        if (installer is null || manifestAsset is null || signatureAsset is null ||
            installer.Size is <= 0 or > ReleaseManifestTrust.MaximumInstallerBytes ||
            manifestAsset.Size is <= 0 or > ReleaseManifestTrust.MaximumManifestBytes ||
            signatureAsset.Size is <= 0 or > ReleaseManifestTrust.MaximumSignatureBytes)
            return null;
        if (!Uri.TryCreate(installer.BrowserDownloadUrl, UriKind.Absolute, out var installerUri) ||
            !Uri.TryCreate(manifestAsset.BrowserDownloadUrl, UriKind.Absolute, out var manifestUri) ||
            !Uri.TryCreate(signatureAsset.BrowserDownloadUrl, UriKind.Absolute, out var signatureUri) ||
            !IsExpectedAssetUri(installerUri, _repository, version.ToString(), InstallerAssetName) ||
            !IsExpectedAssetUri(manifestUri, _repository, version.ToString(), ManifestAssetName) ||
            !IsExpectedAssetUri(signatureUri, _repository, version.ToString(), ManifestSignatureAssetName))
            throw new UpdateSecurityException("UPD-ASSET-URL", "Release asset URL does not match expected GitHub release.");

        using var manifestResponse = await GetResponseAsync(manifestUri, true, cancellationToken);
        if (!manifestResponse.IsSuccessStatusCode) throw new UpdateSecurityException("UPD-MANIFEST-SIGNATURE", "Release manifest is unavailable.");
        var manifestBytes = await ReadBoundedAsync(manifestResponse, ReleaseManifestTrust.MaximumManifestBytes, manifestAsset.Size, cancellationToken);
        using var signatureResponse = await GetResponseAsync(signatureUri, true, cancellationToken);
        if (!signatureResponse.IsSuccessStatusCode) throw new UpdateSecurityException("UPD-MANIFEST-SIGNATURE", "Detached manifest signature is unavailable.");
        var signatureBytes = await ReadBoundedAsync(signatureResponse, ReleaseManifestTrust.MaximumSignatureBytes, signatureAsset.Size, cancellationToken);

        var envelope = new SignedManifestEnvelope(manifestBytes, signatureBytes);
        var manifest = _trust.VerifyAndParse(envelope); // no manifest fields consumed before authentication
        if (manifest.Version != version.ToString() || manifest.InstallerSize != installer.Size) return null;
        return new UpdateRelease(version, false, false, installerUri, installer.Size, manifest, envelope);
    }

    public async Task DownloadInstallerAsync(UpdateRelease release, string destinationPath, CancellationToken cancellationToken)
    {
        if (!_repositoryValid) throw new UpdateSecurityException("UPD-ASSET-URL", "Invalid GitHub repository configuration.");
        var manifest = _trust.VerifyAndParse(release.SignedManifest);
        if (release.Draft || release.Prerelease || release.Manifest != manifest ||
            release.Version.ToString() != manifest.Version || release.InstallerSize != manifest.InstallerSize ||
            !IsExpectedAssetUri(release.InstallerUri, _repository, manifest.Version, InstallerAssetName))
            throw new UpdateSecurityException("UPD-RELEASE-INVALID", "Release candidate metadata changed.");

        using var response = await GetResponseAsync(release.InstallerUri, true, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != manifest.InstallerSize)
            throw new UpdateSecurityException("UPD-SIZE-MISMATCH", "Installer content length differs from signed manifest.");
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var destination = new FileStream(destinationPath, FileMode.CreateNew, FileAccess.Write,
            FileShare.None, bufferSize: 81920, useAsync: true);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer.AsMemory(), cancellationToken)) > 0)
        {
            if (total + read > manifest.InstallerSize)
                throw new UpdateSecurityException("UPD-SIZE-MISMATCH", "Installer exceeds signed size.");
            await destination.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
            total += read;
        }
        if (total != manifest.InstallerSize)
            throw new UpdateSecurityException("UPD-SIZE-MISMATCH", "Installer ended before signed size.");
        await destination.FlushAsync(cancellationToken);
    }

    private static GitHubAssetDto? FindAsset(GitHubReleaseDto release, string name)
    {
        var matches = release.Assets!.Where(asset => asset is not null && asset.Name == name).Take(2).ToArray();
        return matches.Length == 1 ? matches[0] : null;
    }

    private static bool IsReleaseCdn(Uri uri) => uri.IsAbsoluteUri &&
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.IsNullOrEmpty(uri.UserInfo) &&
        string.IsNullOrEmpty(uri.Fragment) && uri.Host is
            "release-assets.githubusercontent.com" or "objects.githubusercontent.com" or "github-releases.githubusercontent.com";

    private async Task<HttpResponseMessage> GetResponseAsync(Uri first, bool allowAssetRedirects, CancellationToken token)
    {
        var next = first;
        for (int redirects = 0; redirects < 5; redirects++)
        {
            if (redirects > 0 && (!allowAssetRedirects || !IsReleaseCdn(next)))
                throw new UpdateSecurityException("UPD-ASSET-URL", "Unexpected asset redirect.");
            var response = await _httpClient.GetAsync(next, HttpCompletionOption.ResponseHeadersRead, token);
            // Defense in depth for injected HttpClient handlers; real client disables auto redirect.
            if (response.RequestMessage?.RequestUri is Uri finalUri && finalUri != next &&
                (!allowAssetRedirects || !IsReleaseCdn(finalUri)))
            {
                response.Dispose();
                throw new UpdateSecurityException("UPD-ASSET-URL", "Unexpected final download host.");
            }
            var status = (int)response.StatusCode;
            if (status is not (301 or 302 or 303 or 307 or 308)) return response;
            var location = response.Headers.Location;
            response.Dispose();
            if (!allowAssetRedirects || location is null)
                throw new UpdateSecurityException("UPD-ASSET-URL", "Unexpected HTTP redirect.");
            next = location.IsAbsoluteUri ? location : new Uri(next, location);
        }
        throw new UpdateSecurityException("UPD-ASSET-URL", "Too many release redirects.");
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, int limit, long? expected, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength is long length &&
            (length > limit || expected.HasValue && length != expected.Value))
            throw new UpdateSecurityException("UPD-MANIFEST-INVALID", "Unexpected metadata size.");
        using var output = new MemoryStream();
        await using var stream = await response.Content.ReadAsStreamAsync(token);
        var buffer = new byte[8192];
        int read;
        while ((read = await stream.ReadAsync(buffer.AsMemory(), token)) != 0)
        {
            if (output.Length + read > limit || expected.HasValue && output.Length + read > expected.Value)
                throw new UpdateSecurityException("UPD-MANIFEST-INVALID", "Metadata exceeds expected size.");
            output.Write(buffer, 0, read);
        }
        if (expected.HasValue && output.Length != expected.Value)
            throw new UpdateSecurityException("UPD-MANIFEST-INVALID", "Metadata size differs.");
        return output.ToArray();
    }

    private sealed class GitHubReleaseDto
    {
        [JsonPropertyName("tag_name")] public string TagName { get; set; } = string.Empty;
        [JsonPropertyName("draft")] public bool? Draft { get; set; }
        [JsonPropertyName("prerelease")] public bool? Prerelease { get; set; }
        [JsonPropertyName("assets")] public GitHubAssetDto[]? Assets { get; set; }
    }

    private sealed class GitHubAssetDto
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("browser_download_url")] public string BrowserDownloadUrl { get; set; } = string.Empty;
        [JsonPropertyName("size")] public long Size { get; set; }
    }
}
