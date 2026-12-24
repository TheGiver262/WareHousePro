using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using QuanLyHangHoa.Updates;

namespace QuanLyHangHoa.Tests.Updates;

public sealed class ManifestHttpProtocolTests : IDisposable
{
    private const string Repository = "TheGiver262/WareHousePro";
    private const string Endpoint = "https://api.github.com/repos/TheGiver262/WareHousePro/releases/latest";
    private const string Base = "https://github.com/TheGiver262/WareHousePro/releases/download/v1.1.0/";
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly byte[] _payload = "known QA installer payload"u8.ToArray();
    private readonly byte[] _manifest;
    private readonly byte[] _signature;
    private readonly ReleaseManifestTrust _trust;

    public ManifestHttpProtocolTests()
    {
        _trust = new(Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo()));
        var manifest = new UpdateManifest
        {
            SchemaVersion = 1, Version = "1.1.0", MinimumClientVersion = "1.0.0",
            MinimumSchemaVersion = 5, MaximumSchemaVersion = 5,
            InstallerAssetName = GitHubReleaseClient.InstallerAssetName,
            InstallerSize = _payload.Length, Sha256 = Convert.ToHexString(SHA256.HashData(_payload)).ToLowerInvariant(),
            BackupRequired = true, PublishedAtUtc = DateTimeOffset.UtcNow, ReleaseNotes = "QA notes"
        };
        _manifest = JsonSerializer.SerializeToUtf8Bytes(manifest,new JsonSerializerOptions {PropertyNamingPolicy=JsonNamingPolicy.CamelCase});
        _signature=Encoding.ASCII.GetBytes(Convert.ToBase64String(_key.SignData(_manifest,HashAlgorithmName.SHA256,DSASignatureFormat.Rfc3279DerSequence)));
    }

    private byte[] ReleaseMetadata(bool omitSignature=false, bool invalidAssetUrl=false,bool omitDraft=false,
        string? manifestUrl=null,string tag="v1.1.0",bool duplicateSignature=false,int? manifestSize=null)
    {
        var assets = new List<object>
        {
            new{name=GitHubReleaseClient.InstallerAssetName, size=_payload.Length, browser_download_url=Base+GitHubReleaseClient.InstallerAssetName},
            new{name=GitHubReleaseClient.ManifestAssetName, size=manifestSize??_manifest.Length, browser_download_url=manifestUrl??(invalidAssetUrl?"https://example.test/manifest":Base+GitHubReleaseClient.ManifestAssetName)}
        };
        if(!omitSignature) assets.Add(new{name=GitHubReleaseClient.ManifestSignatureAssetName,size=_signature.Length,browser_download_url=Base+GitHubReleaseClient.ManifestSignatureAssetName});
        if(duplicateSignature) assets.Add(new{name=GitHubReleaseClient.ManifestSignatureAssetName,size=_signature.Length,browser_download_url=Base+GitHubReleaseClient.ManifestSignatureAssetName});
        return omitDraft
            ? JsonSerializer.SerializeToUtf8Bytes(new{tag_name=tag,prerelease=false,assets})
            : JsonSerializer.SerializeToUtf8Bytes(new{tag_name=tag,draft=false,prerelease=false,assets});
    }

    private static HttpResponseMessage Ok(byte[] bytes)=>new(HttpStatusCode.OK){Content=new ByteArrayContent(bytes)};
    private static HttpResponseMessage Redirect(string uri)
    {
        var response=new HttpResponseMessage(HttpStatusCode.Redirect);
        response.Headers.Location=new Uri(uri);
        return response;
    }
    private sealed class Transport(Func<string,HttpResponseMessage> response) : HttpMessageHandler
    {
        public List<string> Requests {get;}=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
        {
            var url=request.RequestUri!.AbsoluteUri;
            Requests.Add(url);
            var result=response(url);
            result.RequestMessage=request;
            return Task.FromResult(result);
        }
    }

    [Fact]
    public async Task Fetches_the_three_exact_assets_then_streams_only_the_authenticated_installer()
    {
        const string cdn="https://release-assets.githubusercontent.com/payload?token=qa";
        using var handler=new Transport(url=>url switch
        {
            Endpoint=>Ok(ReleaseMetadata()),
            Base+GitHubReleaseClient.ManifestAssetName=>Ok(_manifest),
            Base+GitHubReleaseClient.ManifestSignatureAssetName=>Ok(_signature),
            Base+GitHubReleaseClient.InstallerAssetName=>Redirect(cdn),cdn=>Ok(_payload),
            _=>throw new InvalidOperationException(url)
        });
        using var http=new HttpClient(handler);
        var client=new GitHubReleaseClient(http,Repository,_trust);
        var release=await client.GetLatestAsync(default);
        Assert.NotNull(release);
        Assert.Equal("1.1.0",release.Manifest.Version);
        Assert.True(release.SignedManifest!.ContentEquals(new(_manifest,_signature)));
        Assert.Equal(3,handler.Requests.Count);
        var path=Path.Combine(Path.GetTempPath(),"WareProHttp-"+Guid.NewGuid().ToString("N"));
        try
        {
            await client.DownloadInstallerAsync(release,path,default);
            Assert.Equal(_payload,await File.ReadAllBytesAsync(path));
            Assert.Equal(5,handler.Requests.Count);
        }
        finally { File.Delete(path); }
    }

    [Theory]
    [InlineData(true,false)]
    [InlineData(false,true)]
    public async Task Missing_signature_asset_or_required_metadata_never_fetches_manifest(bool omitSignature,bool omitDraft)
    {
        using var handler=new Transport(_=>Ok(ReleaseMetadata(omitSignature:omitSignature,omitDraft:omitDraft)));
        using var http=new HttpClient(handler);
        var client=new GitHubReleaseClient(http,Repository,_trust);
        Assert.Null(await client.GetLatestAsync(default));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Off_host_manifest_asset_is_not_requested()
    {
        using var handler=new Transport(_=>Ok(ReleaseMetadata(invalidAssetUrl:true)));
        using var http=new HttpClient(handler);
        var client=new GitHubReleaseClient(http,Repository,_trust);
        var error=await Assert.ThrowsAsync<UpdateSecurityException>(()=>client.GetLatestAsync(default));
        Assert.Equal("UPD-ASSET-URL",error.Code);
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Off_host_redirect_rejected_before_following()
    {
        using var handler=new Transport(url=>url==Endpoint ? Ok(ReleaseMetadata()) : Redirect("https://example.test/not-allowed"));
        using var http=new HttpClient(handler);
        var client=new GitHubReleaseClient(http,Repository,_trust);
        var error=await Assert.ThrowsAsync<UpdateSecurityException>(()=>client.GetLatestAsync(default));
        Assert.Equal("UPD-ASSET-URL",error.Code);
        Assert.Equal(2,handler.Requests.Count);
        Assert.DoesNotContain(handler.Requests,x=>x.Contains("example.test",StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("TheGiver262/WareHousePro?bad")]
    [InlineData("../WareHousePro")]
    [InlineData("TheGiver262/..")]
    [InlineData("TheGiver262/WareHousePro/extra")]
    public async Task Unsafe_custom_repo_fails_before_http(string repo)
    {
        using var handler=new Transport(_=>throw new InvalidOperationException("Unexpected request"));
        using var http=new HttpClient(handler);
        var client=new GitHubReleaseClient(http,repo,_trust);
        await Assert.ThrowsAsync<UpdateSecurityException>(()=>client.GetLatestAsync(default));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Missing_signature_response_rejects_even_with_valid_manifest()
    {
        using var handler=new Transport(url=>url switch
        {
            Endpoint=>Ok(ReleaseMetadata()),Base+GitHubReleaseClient.ManifestAssetName=>Ok(_manifest),
            Base+GitHubReleaseClient.ManifestSignatureAssetName=>new HttpResponseMessage(HttpStatusCode.NotFound),
            _=>throw new InvalidOperationException(url)
        });
        using var http=new HttpClient(handler);
        var client=new GitHubReleaseClient(http,Repository,_trust);
        var error=await Assert.ThrowsAsync<UpdateSecurityException>(()=>client.GetLatestAsync(default));
        Assert.Equal("UPD-MANIFEST-SIGNATURE",error.Code);
    }

    [Theory]
    [InlineData("http://github.com/TheGiver262/WareHousePro/releases/download/v1.1.0/warepro-update.json")]
    [InlineData("https://user@github.com/TheGiver262/WareHousePro/releases/download/v1.1.0/warepro-update.json")]
    [InlineData("https://github.com:444/TheGiver262/WareHousePro/releases/download/v1.1.0/warepro-update.json")]
    [InlineData("https://github.com/TheGiver262/WareHousePro/releases/download/v1.1.0/warepro-update.json?alt=1")]
    [InlineData("https://github.com/TheGiver262/WareHousePro/releases/download/v1.1.0/../v1.1.0/warepro-update.json")]
    [InlineData("https://github.com/TheGiver262/WareHousePro/releases/download/v1.1.0/%77arepro-update.json")]
    public async Task Noncanonical_asset_uri_rejected_before_request(string uri)
    {
        using var handler=new Transport(_=>Ok(ReleaseMetadata(manifestUrl:uri)));
        using var http=new HttpClient(handler);
        await Assert.ThrowsAsync<UpdateSecurityException>(()=>new GitHubReleaseClient(http,Repository,_trust).GetLatestAsync(default));
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData("1.1.0",false,false)]
    [InlineData("v1.1.0-beta.1",false,false)]
    [InlineData("v1.1.0",true,false)]
    [InlineData("v1.1.0",false,true)]
    public async Task Incorrect_tag_duplicate_signature_or_oversized_metadata_rejected(string tag,bool duplicate,bool oversized)
    {
        using var handler=new Transport(_=>Ok(ReleaseMetadata(tag:tag,duplicateSignature:duplicate,manifestSize:oversized?ReleaseManifestTrust.MaximumManifestBytes+1:null)));
        using var http=new HttpClient(handler);
        Assert.Null(await new GitHubReleaseClient(http,Repository,_trust).GetLatestAsync(default));
        Assert.Single(handler.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Manifest_stream_length_mismatch_rejected(bool oversized)
    {
        var altered=oversized?_manifest.Concat(new byte[]{0}).ToArray():_manifest[..^1];
        using var handler=new Transport(url=>url==Endpoint?Ok(ReleaseMetadata()):Ok(altered));
        using var http=new HttpClient(handler);
        await Assert.ThrowsAsync<UpdateSecurityException>(()=>new GitHubReleaseClient(http,Repository,_trust).GetLatestAsync(default));
        Assert.Equal(2,handler.Requests.Count);
    }

    [Fact]
    public async Task Tampered_detached_signature_does_not_yield_release()
    {
        var bad=(byte[])_signature.Clone();bad[0]=(byte)(bad[0]=='A'?'B':'A');
        using var handler=new Transport(url=>url switch
        {
            Endpoint=>Ok(ReleaseMetadata()),Base+GitHubReleaseClient.ManifestAssetName=>Ok(_manifest),
            Base+GitHubReleaseClient.ManifestSignatureAssetName=>Ok(bad),_=>throw new InvalidOperationException(url)
        });
        using var http=new HttpClient(handler);
        var error=await Assert.ThrowsAsync<UpdateSecurityException>(()=>new GitHubReleaseClient(http,Repository,_trust).GetLatestAsync(default));
        Assert.Equal("UPD-MANIFEST-SIGNATURE",error.Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Signed_installer_stream_cannot_be_shorter_or_larger_than_manifest(bool oversized)
    {
        var altered=oversized?_payload.Concat(new byte[]{0}).ToArray():_payload[..^1];
        using var handler=new Transport(url=>url switch
        {
            Endpoint=>Ok(ReleaseMetadata()),Base+GitHubReleaseClient.ManifestAssetName=>Ok(_manifest),
            Base+GitHubReleaseClient.ManifestSignatureAssetName=>Ok(_signature),
            Base+GitHubReleaseClient.InstallerAssetName=>new HttpResponseMessage(HttpStatusCode.OK){Content=new StreamContent(new NonSeekableStream(altered))},
            _=>throw new InvalidOperationException(url)
        });
        using var http=new HttpClient(handler);
        var client=new GitHubReleaseClient(http,Repository,_trust);
        var release=(await client.GetLatestAsync(default))!;
        var path=Path.Combine(Path.GetTempPath(),"WareProHttp-"+Guid.NewGuid().ToString("N"));
        try
        {
            var error=await Assert.ThrowsAsync<UpdateSecurityException>(()=>client.DownloadInstallerAsync(release,path,default));
            Assert.Equal("UPD-SIZE-MISMATCH",error.Code);
            if(File.Exists(path)) Assert.True(new FileInfo(path).Length<=_payload.Length);
        }
        finally { File.Delete(path); }
    }

    private sealed class NonSeekableStream(byte[] bytes):MemoryStream(bytes)
    {
        public override bool CanSeek=>false;
    }

    [Fact]
    public void Embedded_key_present_and_non_p256_or_bad_spki_rejected()
    {
        // Public source is the approved release key only; tests never access its private counterpart.
        Assert.True(ReleaseManifestTrust.FromEmbeddedKey().HasTrustedKey);
        using var other=ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.False(new ReleaseManifestTrust(Convert.ToBase64String(other.ExportSubjectPublicKeyInfo())).HasTrustedKey);
        Assert.False(new ReleaseManifestTrust("bad").HasTrustedKey);
        Assert.False(new ReleaseManifestTrust(Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo().Concat(new byte[]{0}).ToArray())).HasTrustedKey);
        Assert.True(new ReleaseManifestTrust(Convert.ToBase64String(_key.ExportSubjectPublicKeyInfo())+"\r\n").HasTrustedKey);
    }

    public void Dispose()=>_key.Dispose();
}
