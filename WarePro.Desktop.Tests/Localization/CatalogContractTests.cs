using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using QuanLyHangHoa.Localization;

namespace QuanLyHangHoa.Tests.Localization;

public sealed class CatalogContractTests
{
    [Fact]
    public void Every_embedded_catalog_has_unique_keys_complete_translations_and_matching_format_arguments()
    {
        var assembly = typeof(Localizer).Assembly;
        var names = assembly.GetManifestResourceNames().Where(n => n.StartsWith("QuanLyHangHoa.Localization.Catalogs.", StringComparison.Ordinal) && n.EndsWith(".json")).ToArray();
        Assert.True(names.Length >= 5);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var name in names)
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var contents = JsonDocument.Parse(stream);
            foreach (var entry in contents.RootElement.EnumerateObject())
            {
                Assert.True(keys.Add(entry.Name), "Duplicate localization key: " + entry.Name);
                var vi = entry.Value.GetProperty("vi").GetString()!;
                var en = entry.Value.GetProperty("en").GetString()!;
                Assert.False(string.IsNullOrWhiteSpace(vi), entry.Name);
                Assert.False(string.IsNullOrWhiteSpace(en), entry.Name);
                Assert.DoesNotContain('\uFFFD', vi);
                Assert.DoesNotContain('\uFFFD', en);
                Assert.Equal(Arguments(vi), Arguments(en));
            }
        }
        Assert.True(keys.Count >= 1700);
        var repository = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var project = Path.Combine(repository, "WarePro.Desktop");
        foreach (var path in Directory.EnumerateFiles(project, "*.xaml", SearchOption.AllDirectories))
        {
            if (path.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj")) continue;
            foreach (Match item in Regex.Matches(File.ReadAllText(path), @"loc:Tr\s+Key=([^}\s]+)"))
                Assert.True(keys.Contains(item.Groups[1].Value), "Unknown catalog key: " + item.Groups[1].Value + " in " + Path.GetFileName(path));
        }
    }

    private static string[] Arguments(string value) => Regex.Matches(value, @"(?<!\{)\{(\d+)(?:[^{}]*)\}(?!\})")
        .Select(m => m.Groups[1].Value).OrderBy(x => x, StringComparer.Ordinal).ToArray();
}
