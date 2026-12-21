using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace WithK.App.Design;

/// <summary>Visível quando o valor é falso, nulo ou zero.</summary>
public sealed class HiddenConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is null or false or 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
