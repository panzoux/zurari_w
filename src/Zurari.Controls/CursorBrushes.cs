using System.Windows.Media;

namespace Zurari.Controls;

/// <summary>
/// The cursor row's colours, shared by every list that has a cursor - the columns
/// (<c>Themes/Generic.xaml</c> reads these with <c>x:Static</c>) and the report window - so a list
/// that looks like a column also behaves like one: the strong cursor where the keys are, the weak
/// cursor everywhere else.
/// </summary>
public static class CursorBrushes
{
    /// <summary>The cursor row of the column (or list) that has the keys: pale blue, normal text.</summary>
    public static readonly Brush Strong = Frozen(Color.FromRgb(0xB3, 0xD3, 0xF2));

    /// <summary>The cursor row of a column (or list) that does not have the keys: light grey.</summary>
    public static readonly Brush Weak = Frozen(Color.FromRgb(0xE0, 0xE0, 0xE0));

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
