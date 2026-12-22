using Microsoft.Maui.Controls.Shapes;
using TaskBoard.Core;
using TaskBoard.Core.ViewModels;

namespace TaskBoard.Mobile.Views;

/// <summary>
/// A card that can be dragged sideways: right moves it forward, left moves it back. The column it would
/// go to shows behind it. The touches come from BoardSwipe.
/// </summary>
public sealed class CardView : Grid
{
    /// <summary>How far a card must be dragged, in dp, to move it.</summary>
    private const double Enough = 100;

    private readonly View _face;
    private readonly CardStatus _status;
    private readonly Action<Guid, bool> _move;
    private readonly Label _target = new() { TextColor = Colors.White, FontAttributes = FontAttributes.Bold, VerticalOptions = LayoutOptions.Center, Margin = new Thickness(16, 0) };
    private readonly Border _behind;

    /// <param name="move">Moves the card with this id; true is forward.</param>
    public CardView(View face, CardStatus status, Action<Guid, bool> move)
    {
        (_face, _status, _move) = (face, status, move);
        Margin = new Thickness(0, 0, 0, 10);
        _behind = new Border
        {
            BackgroundColor = Palette.CardBorder, StrokeThickness = 0, Content = _target, IsVisible = false,
            StrokeShape = new RoundRectangle { CornerRadius = 12 }
        };
        Children.Add(_behind);
        Children.Add(face);
    }

    private bool CanMove(double x) => x > 0 ? _status != CardStatus.Done : _status != CardStatus.Todo;

    public void Drag(double x)
    {
        bool can = CanMove(x);
        _face.TranslationX = can ? x : x / 6; // nowhere to go: the card resists and springs back
        _behind.IsVisible = can;
        if (!can) return;
        _behind.BackgroundColor = Math.Abs(x) >= Enough ? Palette.Accent : Palette.CardBorder;
        _target.Text = (_status + (x > 0 ? 1 : -1)).ToString().ToUpperInvariant();
        _target.HorizontalOptions = x > 0 ? LayoutOptions.Start : LayoutOptions.End;
    }

    public void Release(double x)
    {
        _behind.IsVisible = false;
        if (Math.Abs(x) >= Enough && CanMove(x) && BindingContext is CardDisplay card)
        {
            _face.TranslationX = 0; // the list reuses this view for another card
            _move(card.Id, x > 0);
        }
        else _ = _face.TranslateToAsync(0, 0, 150);
    }
}
