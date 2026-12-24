using QuanLyHangHoa.Localization;
using System.Xml.Linq;
using QuanLyHangHoa.ViewModels;

namespace QuanLyHangHoa.Tests.ViewModels;

public class UpdateNavigationContractTests
{
    [Fact]
    public void Main_window_exposes_update_menu_and_available_badge()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var xaml = File.ReadAllText(Path.Combine(root, "WarePro.Desktop", "MainWindow.xaml"));

        var menu = XDocument.Parse(xaml).Descendants().Single(e =>
            e.Name.LocalName == "RadioButton" && ((string?)e.Attribute("Command"))?.Contains("OpenUpdateViewCommand", StringComparison.Ordinal) == true);
        var localized = (string?)menu.Attribute("Content") ?? string.Empty;
        Assert.StartsWith("{loc:Tr Key=", localized, StringComparison.Ordinal);
        var key = localized["{loc:Tr Key=".Length..^1];
        var loc = new Localizer(null);
        Assert.Equal("Cập nhật WarePro", loc[key]);
        loc.Language = "en";
        Assert.Equal("WarePro updates", loc[key]);
        Assert.Contains("OpenUpdateViewCommand", xaml, StringComparison.Ordinal);
        Assert.Contains("HasUpdateAvailable", xaml, StringComparison.Ordinal);
        Assert.DoesNotContain("WebBrowser", xaml, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Main_view_model_generates_the_update_navigation_command()
    {
        Assert.NotNull(typeof(MainViewModel).GetProperty("OpenUpdateViewCommand"));
        Assert.NotNull(typeof(MainViewModel).GetProperty("HasUpdateAvailable"));
        Assert.NotNull(typeof(MainViewModel).GetMethod("CheckForUpdatesAutomaticallyAsync"));
    }
}
