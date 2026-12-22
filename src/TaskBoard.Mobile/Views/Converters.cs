using System.Globalization;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>Priority pill colours, the same as the desktop's.</summary>
public sealed class PriorityColorConverter(bool text) : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        (value is Priority priority ? priority : Priority.Medium, text) switch
        {
            (Priority.High, false) => Color.FromArgb("#C9463D"),
            (Priority.Medium, false) => Color.FromArgb("#D9A21B"),
            (_, false) => Color.FromArgb("#3A9A68"),
            (Priority.Medium, true) => Color.FromArgb("#2A2000"),
            _ => Colors.White
        };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>Red when true (an overdue date), muted otherwise.</summary>
public sealed class OverdueColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Palette.Error : Palette.TextMuted;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ChipColorConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is StatusChip chip
            ? chip.Kind switch
            {
                ChipKind.Ok => Color.FromArgb("#2F7D57"),
                ChipKind.Busy => Color.FromArgb("#2D4170"),
                ChipKind.Warning => Color.FromArgb("#9A7416"),
                _ => Color.FromArgb("#A8403A")
            }
            : Palette.Card;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>True when a list is empty, to show the "Nothing here." label.</summary>
public sealed class CountIsZeroConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is 0;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
