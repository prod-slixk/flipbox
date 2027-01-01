using System.Globalization;
using System.Windows.Data;

namespace Flipbox.App.Controls;

/// <summary>Binds a group of radio buttons to one value: a button is checked when the value is its ConverterParameter,
/// and checking it sets the value.</summary>
public sealed class IsChoiceConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Equals(value, parameter);

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? parameter : Binding.DoNothing;
}
