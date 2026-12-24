using System.IO;
using System.Xml.Linq;

namespace QuanLyHangHoa.Tests.Deployment;

public class PublishContractTests
{
    private static readonly string RepoRoot = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    [Fact]
    public void ReadyToRun_profile_is_self_contained_win_x64_without_debug_artifacts()
    {
        var profile = XDocument.Load(Path.Combine(
            RepoRoot,
            "WarePro.Desktop",
            "Properties",
            "PublishProfiles",
            "ReadyToRun-x64.pubxml"));

        Assert.Equal("win-x64", Property(profile, "RuntimeIdentifier"));
        Assert.Equal("true", Property(profile, "SelfContained"));
        Assert.Equal("true", Property(profile, "PublishReadyToRun"));
        Assert.Equal("false", Property(profile, "PublishSingleFile"));
        Assert.Equal("None", Property(profile, "DebugType"));
        Assert.Equal("false", Property(profile, "DebugSymbols"));
    }

    [Fact]
    public void Project_uses_one_release_version_for_all_Windows_metadata()
    {
        var project = XDocument.Load(Path.Combine(RepoRoot, "WarePro.Desktop", "WarePro.Desktop.csproj"));

        var version = Property(project, "VersionPrefix");
        Assert.NotNull(version);
        Assert.Matches(@"^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)$", version!);
        var installer = File.ReadAllText(Path.Combine(RepoRoot, "installer", "WarePro.iss"));
        Assert.Contains($"#define MyAppVersion \"{version}\"", installer, StringComparison.Ordinal);
        Assert.Equal("$(VersionPrefix)", Property(project, "Version"));
        Assert.Equal("$(VersionPrefix).0", Property(project, "AssemblyVersion"));
        Assert.Equal("$(VersionPrefix).0", Property(project, "FileVersion"));
        Assert.Equal("$(VersionPrefix)", Property(project, "InformationalVersion"));
        Assert.Equal("true", Property(project, "GenerateAssemblyInfo"));
        Assert.Contains(project.Descendants(), element =>
            element.Name.LocalName == "WareProPublisherThumbprint");

        var publisherMetadata = project.Descendants().SingleOrDefault(element =>
            element.Name.LocalName == "AssemblyMetadata"
            && (string?)element.Attribute("Include") == "WareProPublisherThumbprint");
        Assert.NotNull(publisherMetadata);
        Assert.Equal("$(WareProPublisherThumbprint)",
            (string?)publisherMetadata.Attribute("Value"));
    }

    [Fact]
    public void Setup_helper_uses_one_release_version_for_all_Windows_metadata()
    {
        var appProject = XDocument.Load(Path.Combine(
            RepoRoot,
            "WarePro.Desktop",
            "WarePro.Desktop.csproj"));
        var project = XDocument.Load(Path.Combine(
            RepoRoot,
            "WarePro.SetupHelper",
            "WarePro.SetupHelper.csproj"));

        Assert.Equal(Property(appProject, "VersionPrefix"), Property(project, "VersionPrefix"));
        Assert.Equal("$(VersionPrefix)", Property(project, "Version"));
        Assert.Equal("$(Version).0", Property(project, "AssemblyVersion"));
        Assert.Equal("$(Version).0", Property(project, "FileVersion"));
        Assert.Equal("$(Version)", Property(project, "InformationalVersion"));
    }

    [Fact]
    public void Project_publishes_the_seed_workbook_with_the_app()
    {
        var project = XDocument.Load(Path.Combine(RepoRoot, "WarePro.Desktop", "WarePro.Desktop.csproj"));
        var seed = project.Descendants().SingleOrDefault(element =>
            element.Name.LocalName == "Content"
            && (string?)element.Attribute("Include") == @"..\Database\warepro_database_seed.xlsx");

        Assert.NotNull(seed);
        Assert.Equal("PreserveNewest", seed!.Element(seed.Name.Namespace + "CopyToOutputDirectory")?.Value);
        Assert.Equal("PreserveNewest", seed.Element(seed.Name.Namespace + "CopyToPublishDirectory")?.Value);
    }
    private static string? Property(XContainer document, string name) =>
        document.Descendants().SingleOrDefault(element => element.Name.LocalName == name)?.Value;
}
