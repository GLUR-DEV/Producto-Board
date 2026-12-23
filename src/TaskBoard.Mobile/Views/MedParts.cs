using CommunityToolkit.Maui.Markup;
using Microsoft.Maui.Controls.Shapes;
using TaskBoard.Core;

namespace TaskBoard.Mobile.Views;

/// <summary>Pieces that the medication pages share.</summary>
internal static class MedParts
{
    private static readonly PathGeometryConverter Parser = new();

    public static Geometry Shape(MedShape shape) => (Geometry)Parser.ConvertFromInvariantString(MedLook.Path(shape))!;
    public static Color Color(int color) => Microsoft.Maui.Graphics.Color.FromArgb(MedLook.Hex(color));

    /// <summary>The coloured shape of a medication, from the Color and Shape of the bound row.</summary>
    public static View Icon() => new Microsoft.Maui.Controls.Shapes.Path
        {
            WidthRequest = 26, HeightRequest = 26, Aspect = Stretch.Uniform, StrokeThickness = 0, VerticalOptions = LayoutOptions.Start,
            Margin = new Thickness(0, 2, 0, 0)
        }
        .Bind(Microsoft.Maui.Controls.Shapes.Path.DataProperty, "Shape", convert: (MedShape shape) => Shape(shape))
        .Bind(Microsoft.Maui.Controls.Shapes.Shape.FillProperty, "Color", convert: (int color) => (Brush)new SolidColorBrush(Color(color)));

    public static Label Heading(string text) => new() { Text = text, TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold };

    public static Label Muted(string path, string? visiblePath = null)
    {
        var label = new Label { TextColor = Palette.TextMuted, FontSize = 14 }.Bind(Label.TextProperty, path);
        return visiblePath is null ? label : label.Bind(VisualElement.IsVisibleProperty, visiblePath);
    }

    public static Border Card(View content) => new()
    {
        BackgroundColor = Palette.Card, Stroke = Palette.CardBorder, StrokeThickness = 1,
        StrokeShape = new RoundRectangle { CornerRadius = 12 }, Padding = 12, Content = content
    };

    /// <summary>A list that is as long as its rows, inside a page that scrolls.</summary>
    public static VerticalStackLayout Rows(string path, Func<View> template)
    {
        var rows = new VerticalStackLayout { Spacing = 10 }.Bind(BindableLayout.ItemsSourceProperty, path);
        BindableLayout.SetItemTemplate(rows, new DataTemplate(template));
        return rows;
    }

    public static void OnTap(View view, Func<Task> tapped)
    {
        var tap = new TapGestureRecognizer();
        tap.Tapped += async (_, _) => await tapped();
        view.GestureRecognizers.Add(tap);
    }

    /// <summary>The bar with Cancel, a title and Save on top of an editor.</summary>
    public static Grid EditorHeader(string title, Func<Task> cancel, Func<Task> save)
    {
        var cancelButton = CardEditorPage.SmallButton("Cancel", Palette.Column);
        cancelButton.Clicked += async (_, _) => await cancel();
        var saveButton = CardEditorPage.SmallButton("Save", Palette.Accent);
        saveButton.Clicked += async (_, _) => await save();
        var header = new Grid
        {
            Padding = new Thickness(16, 8), BackgroundColor = Palette.Chrome,
            ColumnDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
        };
        header.Add(cancelButton, 0);
        header.Add(new Label
        {
            Text = title, TextColor = Palette.Text, FontSize = 18, FontAttributes = FontAttributes.Bold,
            HorizontalOptions = LayoutOptions.Center, VerticalOptions = LayoutOptions.Center
        }, 1);
        header.Add(saveButton, 2);
        return header;
    }
}

/// <summary>Lets one thing happen at a time, so a double tap does not open two pages.</summary>
internal sealed class OneAtATime
{
    private bool _busy;

    public async Task RunAsync(Func<Task> work)
    {
        if (_busy) return;
        _busy = true;
        try { await work(); }
        finally { _busy = false; }
    }
}
