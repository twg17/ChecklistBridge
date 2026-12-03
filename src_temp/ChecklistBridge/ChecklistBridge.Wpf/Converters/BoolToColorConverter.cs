using System;
using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace ChecklistBridge.Wpf.Converters;

public class BoolToColorConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is true)
        {
            return new SolidColorBrush(Color.FromRgb(209, 250, 229)); // светло-зеленый
        }
        return new SolidColorBrush(Color.FromRgb(243, 244, 246)); // серый
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
    {
        throw new NotImplementedException();
    }
}
