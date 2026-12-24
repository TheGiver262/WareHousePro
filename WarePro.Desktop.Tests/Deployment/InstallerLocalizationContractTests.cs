using System.Text.RegularExpressions;

namespace QuanLyHangHoa.Tests.Deployment;

public class InstallerLocalizationContractTests
{
    private static readonly string Root = Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));

    [Fact]
    public void Installer_offers_two_languages_with_vendor_notice()
    {
        var script = File.ReadAllText(Path.Combine(Root, "installer", "WarePro.iss"));
        Assert.Contains("[Languages]", script, StringComparison.Ordinal);
        Assert.Contains("Name: \"vi\"", script, StringComparison.Ordinal);
        Assert.Contains("Name: \"en\"", script, StringComparison.Ordinal);
        Assert.Contains("languages\\Vietnamese.isl", script, StringComparison.Ordinal);
        var translation = File.ReadAllText(Path.Combine(Root, "installer", "languages", "Vietnamese.isl"));
        Assert.Contains("LanguageID=$042A", translation, StringComparison.OrdinalIgnoreCase);
        Assert.True(File.Exists(Path.Combine(Root, "installer", "languages", "INNO-SETUP-LICENSE.txt")));
    }

    [Fact]
    public void Every_warehouse_installer_message_has_both_languages_and_matching_format_parameters()
    {
        var script = File.ReadAllText(Path.Combine(Root, "installer", "WarePro.iss"));
        var sql = File.ReadAllText(Path.Combine(Root, "installer", "includes", "SqlExpress2022.iss"));
        var pairs = Regex.Matches(script, @"(?m)^((?:vi|en))\.(Wp[A-Za-z0-9]+)=(.+)\r?$")
            .Cast<Match>().GroupBy(m => m.Groups[2].Value, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.ToDictionary(m => m.Groups[1].Value, m => m.Groups[3].Value.Trim()), StringComparer.Ordinal);
        var refs = Regex.Matches(script + sql, @"(?:CustomMessage\('(?<key>Wp[A-Za-z0-9]+)'\)|\{cm:(?<key>Wp[A-Za-z0-9]+)\})")
            .Cast<Match>().Select(m => m.Groups["key"].Value).Distinct(StringComparer.Ordinal).ToArray();
        Assert.NotEmpty(refs);
        Assert.Equal(pairs.Keys.OrderBy(x => x, StringComparer.Ordinal), refs.OrderBy(x => x, StringComparer.Ordinal));
        foreach (var key in refs)
        {
            Assert.True(pairs[key].ContainsKey("vi"), $"Vietnamese missing: {key}");
            Assert.True(pairs[key].ContainsKey("en"), $"English missing: {key}");
            var vi = pairs[key]["vi"];
            var en = pairs[key]["en"];
            Assert.False(string.IsNullOrWhiteSpace(vi));
            Assert.False(string.IsNullOrWhiteSpace(en));
            Assert.Equal(Regex.Matches(vi, @"%[%ds]").Select(m=>m.Value), Regex.Matches(en, @"%[%ds]").Select(m=>m.Value));
        }
    }
}
