using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace TaskBoard.Mobile.Views;

/// <summary>Full-screen camera that reads the desktop's pairing QR code. Result is null if cancelled.</summary>
public sealed class ScanPage : ContentPage
{
    private readonly TaskCompletionSource<string?> _result = new();

    public Task<string?> Result => _result.Task;

    public ScanPage()
    {
        Title = "Scan the pairing code";
        BackgroundColor = Palette.Window;
        var reader = new CameraBarcodeReaderView
        {
            Options = new BarcodeReaderOptions { Formats = BarcodeFormats.TwoDimensional, AutoRotate = true, Multiple = false }
        };
        reader.BarcodesDetected += (_, e) =>
        {
            string? value = e.Results?.FirstOrDefault()?.Value;
            if (value is not null && value.StartsWith("taskboard://", StringComparison.OrdinalIgnoreCase))
                _result.TrySetResult(value);
        };
        var cancel = new Button { Text = "Cancel", BackgroundColor = Palette.Column, TextColor = Palette.Text, Margin = 16 };
        cancel.Clicked += (_, _) => _result.TrySetResult(null);

        var grid = new Grid
        {
            RowDefinitions = { new RowDefinition(GridLength.Star), new RowDefinition(GridLength.Auto) }
        };
        grid.Add(reader, 0, 0);
        grid.Add(cancel, 0, 1);
        Content = grid;
    }

    // The back button closes the page without a result.
    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        _result.TrySetResult(null);
    }
}
