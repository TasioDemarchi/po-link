using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace PoLink.Windows.Preview;

public sealed class StateVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => parameter?.ToString()?.Split('|').Contains(value?.ToString(), StringComparer.Ordinal) == true
            ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
