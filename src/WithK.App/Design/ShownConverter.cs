using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WithK.App.Design;

/// <summary>Visível quando a contagem é maior que zero.</summary>
public sealed class ShownConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is > 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
