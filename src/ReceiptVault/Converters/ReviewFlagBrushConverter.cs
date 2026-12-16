using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;

namespace ReceiptVault.Converters;

/// <summary>
/// Amber border for Review Card fields whose value carries an uncertainty flag
/// (parameter = "total" / "date"). Input is the document's <c>ReviewFlags</c> string.
/// </summary>
public sealed class ReviewFlagBrushConverter : IValueConverter
{
    private static readonly Brush Flagged = new SolidColorBrush(Color.FromRgb(230, 126, 34));
    private static readonly Brush Normal = Brushes.LightGray;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flags = value as string ?? string.Empty;
        var field = parameter as string ?? string.Empty;
        return flags.Contains(field, StringComparison.OrdinalIgnoreCase) ? Flagged : Normal;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
