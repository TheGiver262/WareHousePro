using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace QuanLyHangHoa.Updates;

/// <summary>Preserves original bytes; signed bytes are never regenerated from parsed JSON.</summary>
public sealed class SignedManifestEnvelope
{
    private readonly byte[] _manifest;
    private readonly byte[] _signature;
    public SignedManifestEnvelope(byte[] manifest, byte[] signature)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(signature);
        if (manifest.Length > ReleaseManifestTrust.MaximumManifestBytes ||
            signature.Length > ReleaseManifestTrust.MaximumSignatureBytes)
            throw new UpdateSecurityException("UPD-MANIFEST-INVALID", "Signed manifest envelope is too large.");
        _manifest = (byte[])manifest.Clone();
        _signature = (byte[])signature.Clone();
    }

    internal ReadOnlySpan<byte> ManifestBytes => _manifest;
    internal ReadOnlySpan<byte> SignatureBytes => _signature;
    internal string ManifestSha256 => Convert.ToHexString(SHA256.HashData(_manifest)).ToLowerInvariant();
    public bool ContentEquals(SignedManifestEnvelope? other) =>
        other is not null && ManifestBytes.SequenceEqual(other.ManifestBytes) &&
        SignatureBytes.SequenceEqual(other.SignatureBytes);
}

/// <summary>Public-only immutable SPKI pin, strict manifest parser and ECDSA verification.</summary>
public sealed class ReleaseManifestTrust
{
    public const int MaximumManifestBytes = 64 * 1024;
    public const int MaximumSignatureBytes = 256;
    public const long MaximumInstallerBytes = 1024L * 1024 * 1024;
    private const string PublicKeyResource = "WarePro.Updates.ReleasePublicKey.spki.base64";
    private const string P256Oid = "1.2.840.10045.3.1.7";
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);
    private static readonly HashSet<string> RequiredProperties = new(StringComparer.Ordinal)
    {
        "schemaVersion", "version", "minimumClientVersion", "minimumSchemaVersion",
        "maximumSchemaVersion", "installerAssetName", "installerSize", "sha256", "mandatory",
        "backupRequired", "publishedAtUtc", "releaseNotes"
    };
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        MaxDepth = 4
    };
    private readonly byte[]? _spki;

    public ReleaseManifestTrust(string? publicSpkiBase64)
    {
        try
        {
            if (string.IsNullOrEmpty(publicSpkiBase64) || publicSpkiBase64.Length > 512) return;
            var bytes = DecodeCanonicalBase64(publicSpkiBase64);
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(bytes, out int consumed);
            if (consumed != bytes.Length || key.KeySize != 256 ||
                key.ExportParameters(false).Curve.Oid.Value != P256Oid) return;
            _spki = bytes;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException)
        {
            // A missing or malformed built-in key is never an unsigned fallback.
        }
    }

    public bool HasTrustedKey => _spki is not null;

    public static ReleaseManifestTrust FromEmbeddedKey()
    {
        try
        {
            using var stream = typeof(ReleaseManifestTrust).Assembly.GetManifestResourceStream(PublicKeyResource);
            if (stream is null || stream.Length > 512) return new(null);
            using var reader = new StreamReader(stream, StrictUtf8, detectEncodingFromByteOrderMarks: false);
            return new(reader.ReadToEnd());
        }
        catch (Exception ex) when (ex is IOException or DecoderFallbackException or ArgumentException)
        {
            return new(null);
        }
    }

    public UpdateManifest VerifyAndParse(SignedManifestEnvelope? envelope)
    {
        if (_spki is null)
            throw new UpdateSecurityException("UPD-MANIFEST-KEY", "Trusted release public key is unavailable.");
        if (envelope is null || envelope.ManifestBytes.IsEmpty || envelope.SignatureBytes.IsEmpty)
            throw new UpdateSecurityException("UPD-MANIFEST-SIGNATURE", "Signed manifest is missing.");
        try
        {
            var signature = DecodeCanonicalBase64(StrictUtf8.GetString(envelope.SignatureBytes));
            if (signature.Length is < 8 or > 80)
                throw new FormatException("Invalid DER signature size.");
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(_spki, out _);
            if (!key.VerifyData(envelope.ManifestBytes, signature, HashAlgorithmName.SHA256,
                    DSASignatureFormat.Rfc3279DerSequence))
                throw new UpdateSecurityException("UPD-MANIFEST-SIGNATURE", "Release manifest signature is invalid.");
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or ArgumentException)
        {
            throw new UpdateSecurityException("UPD-MANIFEST-SIGNATURE", "Release manifest signature is malformed.");
        }

        // Authenticate exact bytes before interpreting ANY fields. Exact schema and duplicate check
        // prevent ambiguous JSON from being interpreted differently by signer/client.
        try
        {
            using var document = JsonDocument.Parse(envelope.ManifestBytes.ToArray(),
                new JsonDocumentOptions { MaxDepth = 4 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
                if (!RequiredProperties.Contains(property.Name) || !seen.Add(property.Name))
                    throw new JsonException();
            if (!seen.SetEquals(RequiredProperties)) throw new JsonException();
            var manifest = JsonSerializer.Deserialize<UpdateManifest>(envelope.ManifestBytes, JsonOptions)
                ?? throw new JsonException();
            var version = SemanticVersion.Parse(manifest.Version);
            var minimum = SemanticVersion.Parse(manifest.MinimumClientVersion);
            if (manifest.SchemaVersion != 1 || version.Prerelease.Count != 0 || minimum.Prerelease.Count != 0 ||
                version.ToString() != manifest.Version || minimum.ToString() != manifest.MinimumClientVersion ||
                minimum.CompareTo(version) > 0 || manifest.MinimumSchemaVersion < 1 ||
                manifest.MaximumSchemaVersion < manifest.MinimumSchemaVersion ||
                manifest.InstallerAssetName != GitHubReleaseClient.InstallerAssetName ||
                manifest.InstallerSize is <= 0 or > MaximumInstallerBytes ||
                manifest.Sha256 is null || manifest.Sha256.Length != 64 ||
                !manifest.Sha256.All(ch => ch is >= '0' and <= '9' or >= 'a' and <= 'f') ||
                !manifest.BackupRequired || manifest.PublishedAtUtc == default || manifest.PublishedAtUtc.Offset != TimeSpan.Zero ||
                string.IsNullOrWhiteSpace(manifest.ReleaseNotes) || manifest.ReleaseNotes.Length > 8000)
                throw new JsonException();
            return manifest;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or ArgumentException or OverflowException)
        {
            throw new UpdateSecurityException("UPD-MANIFEST-INVALID", "Authenticated manifest violates the stable release schema.");
        }
    }

    private static byte[] DecodeCanonicalBase64(string text)
    {
        if (text.EndsWith("\r\n", StringComparison.Ordinal)) text = text[..^2];
        else if (text.EndsWith("\n", StringComparison.Ordinal)) text = text[..^1];
        var decoded = Convert.FromBase64String(text);
        if (Convert.ToBase64String(decoded) != text) throw new FormatException("Noncanonical Base64.");
        return decoded;
    }
}
