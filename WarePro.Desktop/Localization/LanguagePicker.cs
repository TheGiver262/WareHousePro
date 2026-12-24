using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Automation;

namespace QuanLyHangHoa.Localization;

/// <summary>Compact live selector usable even before authentication/SQL initialization.</summary>
public sealed class LanguagePicker : ComboBox
{
    public LanguagePicker()
    {
        SetResourceReference(StyleProperty, "AppComboBoxStyle");
        Margin = new Thickness(0);
        Width = 126;
        MinHeight = 32;
        FontSize = 12;
        VerticalContentAlignment = VerticalAlignment.Center;
        SelectedValuePath = "Tag";
        Items.Add(new ComboBoxItem { Content = "VI · Tiếng Việt", Tag = "vi" });
        Items.Add(new ComboBoxItem { Content = "EN · English", Tag = "en" });
        SetBinding(SelectedValueProperty, new Binding(nameof(Localizer.Language))
        {
            Source = Loc.Current, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged
        });
        SetBinding(ToolTipProperty, new Binding("[shell.language]") { Source = Loc.Current });
        SetBinding(AutomationProperties.NameProperty, new Binding("[shell.language]") { Source = Loc.Current });
    }
}
