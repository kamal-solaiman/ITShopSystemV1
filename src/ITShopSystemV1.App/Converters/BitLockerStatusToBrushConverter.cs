using System.Globalization;
using System.Windows.Data;
using System.Windows.Media;
using ITShopSystemV1.Core.Enums;

namespace ITShopSystemV1.App.Converters;

/// <summary>
/// Converts a <see cref="BitLockerStatus"/> enum value into a frozen Background, Border, or Foreground brush.
/// Pass ConverterParameter="Background", "Border", or "Foreground".
/// </summary>
public sealed class BitLockerStatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush LockedBg = Freeze(0x45, 0x0A, 0x0A);
    private static readonly SolidColorBrush LockedBorder = Freeze(0xDC, 0x26, 0x26);
    private static readonly SolidColorBrush LockedFg = Freeze(0xFC, 0xA5, 0xA5);

    private static readonly SolidColorBrush ProtectedBg = Freeze(0x45, 0x1A, 0x03);
    private static readonly SolidColorBrush ProtectedBorder = Freeze(0xD9, 0x77, 0x06);
    private static readonly SolidColorBrush ProtectedFg = Freeze(0xFC, 0xD3, 0x4D);

    private static readonly SolidColorBrush TransitionalBg = Freeze(0x42, 0x20, 0x06);
    private static readonly SolidColorBrush TransitionalBorder = Freeze(0xCA, 0x8A, 0x04);
    private static readonly SolidColorBrush TransitionalFg = Freeze(0xFD, 0xE0, 0x47);

    private static readonly SolidColorBrush OffBg = Freeze(0x06, 0x4E, 0x3B);
    private static readonly SolidColorBrush OffBorder = Freeze(0x05, 0x96, 0x69);
    private static readonly SolidColorBrush OffFg = Freeze(0x6E, 0xE7, 0xB7);

    private static readonly SolidColorBrush NeutralBg = Freeze(0x1E, 0x29, 0x3B);
    private static readonly SolidColorBrush NeutralBorder = Freeze(0x47, 0x55, 0x69);
    private static readonly SolidColorBrush NeutralFg = Freeze(0x94, 0xA3, 0xB8);
    private static readonly SolidColorBrush UnknownFg = Freeze(0xCB, 0xD5, 0xE1);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var status = value is BitLockerStatus s ? s : BitLockerStatus.Unknown;
        var part = parameter as string ?? "Foreground";

        return status switch
        {
            BitLockerStatus.Locked => Select(part, LockedBg, LockedBorder, LockedFg),
            BitLockerStatus.Protected => Select(part, ProtectedBg, ProtectedBorder, ProtectedFg),
            BitLockerStatus.Suspended or
            BitLockerStatus.Encrypting or
            BitLockerStatus.Decrypting or
            BitLockerStatus.WaitingForActivation or
            BitLockerStatus.Encrypted => Select(part, TransitionalBg, TransitionalBorder, TransitionalFg),
            BitLockerStatus.Off => Select(part, OffBg, OffBorder, OffFg),
            BitLockerStatus.NotApplicable => Select(part, NeutralBg, NeutralBorder, NeutralFg),
            _ => Select(part, NeutralBg, NeutralBorder, UnknownFg)
        };
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush Select(
        string part,
        SolidColorBrush bg,
        SolidColorBrush border,
        SolidColorBrush fg)
    {
        if (part.Equals("Background", StringComparison.OrdinalIgnoreCase)) return bg;
        if (part.Equals("Border", StringComparison.OrdinalIgnoreCase)) return border;
        return fg;
    }

    private static SolidColorBrush Freeze(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
