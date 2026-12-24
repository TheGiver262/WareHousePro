using System.Text.Json;
using QuanLyHangHoa.Services;

namespace QuanLyHangHoa.Tests.Deployment;

public class ReleasePolicyContractTests
{
    private static readonly string Root = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    [Fact]
    public void Update_manifest_schema_requires_integrity_and_compatibility_fields()
    {
        using var document = JsonDocument.Parse(Read("installer", "update-manifest.schema.json"));
        var required = document.RootElement.GetProperty("required")
            .EnumerateArray()
            .Select(item => item.GetString())
            .ToHashSet(StringComparer.Ordinal);

        foreach (var name in new[]
                 {
                     "schemaVersion", "version", "minimumClientVersion",
                     "minimumSchemaVersion", "maximumSchemaVersion",
                     "installerAssetName", "installerSize", "sha256",
                     "mandatory", "backupRequired", "publishedAtUtc", "releaseNotes"
                 })
        {
            Assert.Contains(name, required);
        }
    }

    [Fact]
    public void Release_policy_matches_the_database_compatibility_contract()
    {
        using var document = JsonDocument.Parse(Read("installer", "release-policy.json"));
        var installer = Read("installer", "WarePro.iss");
        var setupHelper = Read("WarePro.SetupHelper", "SetupCommands.cs");
        var policy = document.RootElement;

        Assert.Equal("1.2.0", policy.GetProperty("minimumClientVersion").GetString());
        Assert.Equal(
            DatabaseCompatibilityService.MinimumSupportedSchemaVersion,
            policy.GetProperty("minimumSchemaVersion").GetInt32());
        Assert.Equal(
            DatabaseCompatibilityService.MaximumSupportedSchemaVersion,
            policy.GetProperty("maximumSchemaVersion").GetInt32());
        Assert.Contains("private const int SupportedSchema = 12;", setupHelper, StringComparison.Ordinal);
        Assert.Contains("#define MySchemaRelease 12", installer, StringComparison.Ordinal);
    }

    [Fact]
    public void Release_and_bootstrap_require_verified_actual_inno_engine_version()
    {
        var release = Read("installer", "release", "Invoke-WareProRelease.ps1");
        var bootstrap = Read("installer", "release", "Build-WareProBootstrapBaseline.ps1");
        var stages = Read("installer", "release", "ReleaseStages.ps1");
        var installer = Read("installer", "WarePro.iss");

        Assert.Contains("Test-WareProInnoCompiler -IsccPath $iscc -EvidenceDirectory $run", release);
        Assert.Contains("Test-WareProInnoCompiler -IsccPath $iscc -EvidenceDirectory $run", bootstrap);
        Assert.DoesNotContain("FileMajorPart", release);
        Assert.DoesNotContain("FileMajorPart", bootstrap);
        Assert.Contains("[string[]]$Arguments", bootstrap);
        Assert.Contains("& $File @Arguments", bootstrap);
        Assert.DoesNotContain("[string[]]$Args,", bootstrap);
        Assert.Contains("Get-AuthenticodeSignature -LiteralPath $path", stages);
        Assert.Contains("ISCC.exe','ISCmplr.dll','ISPP.dll", stages);
        Assert.Contains("Pyrsys B.V.", stages);
        Assert.Contains("Output=no", stages);
        Assert.Contains("& $iscc /O- $probe", stages);
        Assert.Contains("Compiler engine version: Inno Setup", stages);
        Assert.Contains("if($value -lt [version]'6.5.0')", stages);
        Assert.Contains("#if VER < EncodeVer(6,5,0,0)", stages);
        Assert.Contains("#if VER < EncodeVer(6,5,0,0)", installer);
        Assert.Contains("#error Inno Setup 6.5 or newer is required.", installer);
        Assert.Contains("compilerVersion=$version.ToString()", stages);
        Assert.Contains("probeLogSha256", stages);
    }

    [Fact]
    public void Installer_and_publish_gate_use_the_approved_public_source_repository()
    {
        Assert.Contains("AppUpdatesURL=https://github.com/TheGiver262/WareHousePro/releases",
            Read("installer", "WarePro.iss"), StringComparison.Ordinal);
        var publication = Read("installer", "release", "Publish-WareProRelease.ps1");
        Assert.Contains("$repo='TheGiver262/WareHousePro'", publication, StringComparison.Ordinal);
        Assert.Contains("$ConfirmRepository -cne $repo", publication, StringComparison.Ordinal);
        Assert.DoesNotContain("WarePro-Releases", publication, StringComparison.Ordinal);
    }

    [Fact]
    public void Release_checks_the_reviewed_sdk_runtime_and_fresh_online_audit()
    {
        using var global = JsonDocument.Parse(Read("global.json"));
        var sdk = global.RootElement.GetProperty("sdk");
        Assert.Equal("disable", sdk.GetProperty("rollForward").GetString());
        Assert.False(sdk.GetProperty("allowPrerelease").GetBoolean());
        var release = Read("installer", "release", "Invoke-WareProRelease.ps1");
        var publish = Read("installer", "release", "Publish-WareProRelease.ps1");
        Assert.Contains("$actualSdk -cne $sdkPin.version", release);
        Assert.Contains("Published self-contained runtime mismatch.", release);
        Assert.Contains("RestoreForceEvaluate=true", release);
        Assert.Contains("--force-evaluate", release);
        Assert.Contains("Runtime payload digest mismatch.", publish);
        Assert.Contains("Unexpected runtime in publication payload.", publish);
    }

    [Fact]
    public void Publication_uses_pinned_manifest_authentication_and_three_verified_assets()
    {
        var signing = Read("installer", "release", "ManifestSigning.ps1");
        var release = Read("installer", "release", "Invoke-WareProRelease.ps1");
        var publisher = Read("installer", "release", "Publish-WareProRelease.ps1");
        var stages = Read("installer", "release", "ReleaseStages.ps1");

        Assert.Contains("WarePro.ReleaseSigning.2026.P256", signing);
        Assert.Contains("Microsoft Software Key Storage Provider", signing);
        Assert.Contains("WarePro.Updates.ReleasePublicKey.spki.base64", signing);
        Assert.Contains("4ac308185dd4055f5b612432fd261df29b5cfeb13c6201e52f800007f1f7b105", signing);
        Assert.Contains("CngExportPolicies.None", signing);
        Assert.Contains("DSASignatureFormat.Rfc3279DerSequence", signing);
        Assert.Contains("HashAlgorithmName.SHA256", signing);
        Assert.DoesNotContain("ExportPkcs8PrivateKey", signing);
        Assert.DoesNotContain("ExportECPrivateKey", signing);
        Assert.Contains("Assert-WareProCompiledPublicKey", release);
        Assert.Contains("PendingPublication", release);
        Assert.Contains("artifactIntegrityAndVersion", stages);
        Assert.Contains("installerAuthenticode", stages);
        Assert.Contains("Write-WareProSignedManifest", publisher);
        Assert.Contains("Assert-WareProManifestArtifact", publisher);
        Assert.Contains("warepro-update.json.sig", publisher);
        Assert.Contains("--target',$head", publisher);
        Assert.Contains("verified-draft-download", publisher);
        Assert.Contains("verified-public-download", publisher);
        Assert.Contains("Assert-Downloaded $download", publisher);
        Assert.Contains("Assert-Downloaded $public", publisher);
        Assert.Contains("NotSigned", publisher);
        Assert.DoesNotContain("release edit --draft=false", release);
    }

    [Fact]
    public void Manual_download_verification_is_read_only_and_requires_detached_signature()
    {
        var verifier = Read("installer", "release", "Verify-WareProDownload.ps1");
        Assert.Contains("warepro-update.json.sig", verifier);
        Assert.Contains("Assert-WareProManifestArtifact", verifier);
        Assert.Contains("Get-FileHash -LiteralPath $installer", verifier);
        Assert.Contains("Get-AuthenticodeSignature -LiteralPath $installer", verifier);
        Assert.DoesNotContain("Start-Process", verifier);
        Assert.DoesNotContain("& $installer", verifier);
        Assert.Contains("Verify-WareProDownload.ps1", Read("docs", "user-guides", "windows-installation.vi.md"));
    }

    private static string Read(params string[] segments)
    {
        var path = segments.Aggregate(Root, Path.Combine);
        return File.ReadAllText(path);
    }
}
