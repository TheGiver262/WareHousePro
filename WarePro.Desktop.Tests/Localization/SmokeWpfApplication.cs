using System.IO;
using System.Windows;
using System.Windows.Markup;
using System.Xml.Linq;

namespace QuanLyHangHoa.Tests.Localization;

/// <summary>
/// Loads the exact App.xaml resource dictionary, including all production compiled
/// theme dictionaries, without ever constructing the production App. WPF dispatches
/// its Startup event even in an offscreen dispatcher pump; this inert Application
/// deliberately omits all production credential/database/startup/update work.
/// </summary>
internal sealed class SmokeWpfApplication : Application
{
    public bool StartupCallbackObserved { get; private set; }
    protected override void OnStartup(StartupEventArgs e) => StartupCallbackObserved = true;

    public void InitializeComponent()
    {
        var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", ".."));
        var production = XDocument.Load(Path.Combine(root, "WarePro.Desktop", "App.xaml")).Root
            ?? throw new InvalidDataException("WarePro App.xaml has no root.");
        var dictionary = production.Elements().Single(e => e.Name.LocalName == "Application.Resources").Elements().Single();
        var merged = dictionary.Elements().Single(e => e.Name.LocalName == "ResourceDictionary.MergedDictionaries");
        // Attach dictionaries one at a time in production declaration order so lazy
        // StaticResource references in later dictionaries can find earlier app resources.
        Resources = new ResourceDictionary();
        _ = typeof(MaterialDesignThemes.Wpf.PackIcon).Assembly;
        foreach (var current in merged.Elements())
        {
            ResourceDictionary parsed;
            if (current.Name.LocalName == "ResourceDictionary" && current.Attribute("Source") is { } source)
            {
                var uri = new Uri(source.Value, UriKind.RelativeOrAbsolute);
                if (!uri.IsAbsoluteUri) uri = new Uri(new Uri("pack://application:,,,/WarePro;component/"), uri);
                parsed = new ResourceDictionary { Source = uri };
            }
            else
            {
                var element = new XElement(current);
                foreach (var declaration in production.Attributes().Where(a => a.IsNamespaceDeclaration))
                    if (element.Attribute(declaration.Name) is null) element.Add(new XAttribute(declaration));
                parsed = (ResourceDictionary)XamlReader.Parse(element.ToString(SaveOptions.DisableFormatting));
            }
            Resources.MergedDictionaries.Add(parsed);
        }
        if (dictionary.Elements().Count() != 1)
            throw new InvalidDataException("Application resources changed; update the isolated resource loader before smoke.");
        foreach (var key in new[] { "MaterialDesignComboBox", "AppComboBoxStyle", "AppBackgroundBrush", "BooleanStatusBadgeTemplate", "InventoryStatusBadgeTemplate", "SidebarItemStyle" })
            if (TryFindResource(key) is null) throw new InvalidDataException("Missing production resource: " + key);
    }
}
