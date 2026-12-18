using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using PaneDock.Core.Services;

namespace PaneDock.App.Controls;

public sealed record CompareBadge(string Label, Brush Background, string Description);

/// <summary>
/// Converts a row entry and pane <see cref="FolderCompareSnapshot"/> into a compact visual pill.
/// </summary>
public sealed class CompareBadgeConverter : IMultiValueConverter
{
    private static readonly Brush OnlyHereBrush = FrozenBrush(0x19, 0x87, 0x54);
    private static readonly Brush NewerBrush = FrozenBrush(0x19, 0x73, 0xC8);
    private static readonly Brush OlderBrush = FrozenBrush(0xC2, 0x6D, 0x10);
    private static readonly Brush SizeBrush = FrozenBrush(0x7C, 0x3A, 0xED);
    private static readonly Brush MismatchBrush = FrozenBrush(0xD7, 0x3F, 0x4C);

    public object? Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length != 3
            || values[0] is not string name
            || values[1] is not bool isDrive
            || isDrive
            || values[2] is not FolderCompareSnapshot snapshot
            || !snapshot.Entries.TryGetValue(name, out var status))
            return null;

        return status.Kind switch
        {
            CompareDifferenceKind.OnlyHere => new CompareBadge("유일", OnlyHereBrush, status.Summary),
            CompareDifferenceKind.Newer => new CompareBadge("최신", NewerBrush, status.Summary),
            CompareDifferenceKind.Older => new CompareBadge("이전", OlderBrush, status.Summary),
            CompareDifferenceKind.SizeDifferent => new CompareBadge("크기", SizeBrush, status.Summary),
            CompareDifferenceKind.TypeMismatch => new CompareBadge("유형", MismatchBrush, status.Summary),
            _ => null
        };
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static Brush FrozenBrush(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
