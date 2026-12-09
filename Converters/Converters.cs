using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Husnexa.Converters;

/// <summary>true → Visible. Set <see cref="Invert"/> for the opposite.</summary>
public sealed class BoolVis : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type t, object p, CultureInfo c) =>
        (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        (value is Visibility.Visible) ^ Invert;
}

/// <summary>Opposite of a bool (for IsEnabled bindings).</summary>
public sealed class NotBool : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is not true;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is not true;
}

/// <summary>
/// Two-way "is this the chosen one?" for radio buttons: true when the bound value equals the
/// parameter; checking the button writes the parameter back. Works for enums and strings.
/// </summary>
public sealed class EqualsBool : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        string.Equals(value?.ToString(), p?.ToString(), StringComparison.Ordinal);

    public object ConvertBack(object value, Type t, object p, CultureInfo c) =>
        value is true ? p : Binding.DoNothing;
}

/// <summary>Visible when the value's text matches the parameter; "A|B" matches either.</summary>
public sealed class EqualsVis : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) =>
        ((p as string ?? p?.ToString() ?? "").Split('|').Contains(value?.ToString() ?? ""))
            ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

/// <summary>Visible when a string is not empty (parameter "invert": when it is empty).</summary>
public sealed class TextVis : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        var has = !string.IsNullOrEmpty(value as string);
        if (p as string == "invert") has = !has;
        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

/// <summary>Visible when a number is above zero (parameter "invert": when it is not).</summary>
public sealed class PositiveVis : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        var positive = value switch
        {
            int i    => i > 0,
            long l   => l > 0,
            double d => d > 0,
            _        => false,
        };
        if (p as string == "invert") positive = !positive;
        return positive ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

/// <summary>Visible when the value is not null. <see cref="Invert"/>: visible when it is null.</summary>
public sealed class NullVis : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type t, object p, CultureInfo c) =>
        (value is not null) ^ Invert ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type t, object p, CultureInfo c) => Binding.DoNothing;
}

/// <summary>"#RRGGBB" → solid brush (graphics-card badge colours are fixed brand colours).</summary>
public sealed class HexBrush : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        try
        {
            var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(value as string ?? "#6B7280"));
            if (p as string == "soft") brush.Opacity = 0.18;
            brush.Freeze();
            return brush;
        }
        catch { return Brushes.Gray; }
    }

    public object ConvertBack(object value, Type t, object p, CultureInfo c) => Binding.DoNothing;
}
