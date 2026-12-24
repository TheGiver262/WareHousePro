using System;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Markup;

namespace QuanLyHangHoa.Localization;

/// <summary>Live localized static text, safe across existing pages and templates.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TrExtension : MarkupExtension
{
    public string Key { get; set; } = "";
    public override object ProvideValue(IServiceProvider serviceProvider) => new Binding($"[{Key}]")
    {
        Source = Loc.Current,
        Mode = BindingMode.OneWay
    }.ProvideValue(serviceProvider);
}

/// <summary>Use only for application-owned status/role/type labels; never for user-entered fields.</summary>
[MarkupExtensionReturnType(typeof(object))]
public class DisplayExtension : MarkupExtension
{
    public string Path { get; set; } = ".";
    public string? StringFormat { get; set; }
    public object? Source { get; set; }
    public RelativeSource? RelativeSource { get; set; }
    public string? ElementName { get; set; }
    public IValueConverter? Converter { get; set; }
    public object? ConverterParameter { get; set; }
    protected virtual IMultiValueConverter ValueConverter => DisplayConverter.Instance;
    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var raw = new Binding(Path) { Mode = BindingMode.OneWay, Converter = Converter, ConverterParameter = ConverterParameter };
        if (Source is not null) raw.Source = Source;
        if (RelativeSource is not null) raw.RelativeSource = RelativeSource;
        if (ElementName is not null) raw.ElementName = ElementName;
        var binding = new MultiBinding { Mode = BindingMode.OneWay, Converter = ValueConverter, StringFormat = StringFormat };
        binding.Bindings.Add(raw);
        binding.Bindings.Add(new Binding(nameof(Localizer.Language)) { Source = Loc.Current, Mode = BindingMode.OneWay });
        return binding.ProvideValue(serviceProvider);
    }
}

internal sealed class DisplayConverter : IMultiValueConverter
{
    public static DisplayConverter Instance { get; } = new();
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => Loc.Display(values.Length > 0 ? values[0] : null);
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Live localized messages from known application errors; template arguments remain literal.</summary>
[MarkupExtensionReturnType(typeof(object))]
public sealed class MessageExtension : DisplayExtension
{
    protected override IMultiValueConverter ValueConverter => MessageConverter.Instance;
}

internal sealed class MessageConverter : IMultiValueConverter
{
    public static MessageConverter Instance { get; } = new();
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
        values.Length == 0 || values[0] is null || values[0] == DependencyProperty.UnsetValue ? string.Empty : Loc.Message(values[0].ToString() ?? string.Empty);
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
