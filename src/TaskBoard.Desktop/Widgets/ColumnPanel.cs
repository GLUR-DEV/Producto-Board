using System.ComponentModel;
using System.Drawing.Drawing2D;
using TaskBoard.Models;

namespace TaskBoard.Widgets;

/// <summary>One board column: header with count, scrolling list of cards, drop highlight, optional Add button.</summary>
internal sealed class ColumnPanel : Control
{
    private readonly HeaderBar _header;
    private readonly VerticalScrollPanel _host;
    private readonly List<CardControl> _cards = new();
    private ContextMenuStrip? _cardMenu;
    private bool _highlight;
    private bool _laying;
    private Panel? _dropLine;
    private Guid? _dropBefore;

    public event Action<TaskItem>? CardSelected;
    public event Action<TaskItem>? CardViewRequested;
    public event Action? AddRequested;
    public event Action? EmptyAreaClicked;

    /// <summary>Raised when a card is dropped: the card, the target column and the card it goes before (null is the end).</summary>
    public event Action<TaskItem, CardStatus, Guid?>? CardDropped;

    public ColumnPanel(CardStatus status, string title, bool showAddButton, string addText = "+ Add card")
    {
        Status = status;
        SetStyle(Gfx.PaintStyles, true);
        BackColor = Theme.Window;
        Padding = new Padding(Dp(10));

        _header = new HeaderBar(title) { Dock = DockStyle.Top, Height = Dp(34) };

        _host = new VerticalScrollPanel { Dock = DockStyle.Fill, BackColor = Theme.Column };
        _host.HandleCreated += (_, _) => Theme.ApplyControlTheme(_host, "DarkMode_Explorer");
        _host.ClientSizeChanged += (_, _) => LayoutItems();
        _host.MouseDown += (_, _) => EmptyAreaClicked?.Invoke();

        // Dock order: the Fill control is added first, edge controls after it.
        Controls.Add(_host);
        if (showAddButton)
        {
            var spacer = new Panel { Dock = DockStyle.Bottom, Height = Dp(8), BackColor = Theme.Column };
            var add = new RoundedButton
            {
                Text = addText,
                Dock = DockStyle.Bottom,
                Height = Dp(30),
                BackColor = Theme.Column
            };
            add.Click += (_, _) => AddRequested?.Invoke();
            Controls.Add(spacer);
            Controls.Add(add);
        }
        Controls.Add(_header);
        DragContext.Ended += EndDrop;

        foreach (var target in new Control[] { this, _host, _header })
        {
            target.AllowDrop = true;
            target.DragEnter += OnDragOver;
            target.DragOver += OnDragOver;
            target.DragLeave += OnDragLeave;
            target.DragDrop += OnDragDrop;
        }
    }

    public CardStatus Status { get; }

    /// <summary>True for the daily task column: its cards show "Daily" instead of a due date.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsDailyList { get; set; }

    /// <summary>Context menu attached to every card in this column.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ContextMenuStrip? CardMenu
    {
        get => _cardMenu;
        set => _cardMenu = value;
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    // ---- Content ------------------------------------------------------------

    public void SetCards(IEnumerable<TaskItem> items, TaskItem? selected)
    {
        int scroll = -_host.AutoScrollPosition.Y;

        foreach (var old in _cards)
        {
            _host.Controls.Remove(old);
            old.Dispose();
        }
        _cards.Clear();

        foreach (var item in items)
        {
            var card = new CardControl(item)
            {
                ContextMenuStrip = _cardMenu,
                IsSelected = ReferenceEquals(item, selected),
                DailyTemplate = IsDailyList
            };
            card.HeightChanged += () => LayoutItems();
            card.CardSelected += t => CardSelected?.Invoke(t);
            card.ViewRequested += t => CardViewRequested?.Invoke(t);
            _cards.Add(card);
            _host.Controls.Add(card);
        }

        LayoutItems();
        _header.Count = _cards.Count;
        if (scroll > 0)
            _host.AutoScrollPosition = new Point(0, scroll);
    }

    public void SetSelected(TaskItem? selected)
    {
        foreach (var card in _cards)
            card.IsSelected = ReferenceEquals(card.Item, selected);
    }

    /// <summary>Shows newly read Git info without building the cards again.</summary>
    public void UpdateGit(Func<TaskItem, Core.RepoInfo?> infoFor)
    {
        bool changed = false;
        foreach (var card in _cards)
        {
            var info = infoFor(card.Item);
            if (info == card.Item.Git) continue;
            card.Item.Git = info;
            card.UpdateFromItem();
            changed = true;
        }
        if (changed) LayoutItems();
    }

    /// <summary>Scrolls the card into view, after it was added or moved by sorting.</summary>
    public void Reveal(Guid id)
    {
        if (_cards.Find(c => c.Item.Id == id) is { } card) _host.ScrollControlIntoView(card);
    }

    /// <summary>
    /// Stacks the cards from top to bottom. Each item's top is the
    /// previous item's top + its height + a gap, so items can never overlap.
    /// </summary>
    private void LayoutItems()
    {
        if (_laying) return;
        _laying = true;
        try
        {
            var items = _cards;

            int gap = Dp(8);
            int width = 0;

            // Widths decide the heights, and the heights decide whether a scrollbar appears
            // (which changes the width), so repeat until the width is stable.
            for (int pass = 0; pass < 5; pass++)
            {
                width = Math.Max(0, _host.ClientSize.Width);
                int total = 0;
                foreach (var item in items)
                {
                    if (item.Width != width) item.Width = width;
                    total += item.Height + gap;
                }
                _host.AutoScrollMinSize = new Size(0, total);
                if (_host.ClientSize.Width == width) break;
            }

            // Children of a scrolling panel are positioned relative to the current scroll offset.
            var origin = _host.AutoScrollPosition;
            int y = 0;
            foreach (var item in items)
            {
                item.SetBounds(origin.X, origin.Y + y, width, item.Height);
                y += item.Height + gap;
            }
        }
        finally
        {
            _laying = false;
        }
    }

    // ---- Drag and drop ------------------------------------------------------

    /// <summary>The daily list and the board are never shown together, so a dragged card always belongs here.</summary>
    private static bool CanDrop => DragContext.Item is not null;

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.Effect = CanDrop ? DragDropEffects.Move : DragDropEffects.None;
        Highlight(CanDrop);
        if (!CanDrop) return;
        var point = _host.PointToClient(new Point(e.X, e.Y));
        AutoScrollWhileDragging(point);
        ShowDropLine(DragContext.Item!, point.Y);
    }

    /// <summary>Shows where the card would land, which outside DONE is always among the cards of its priority.</summary>
    private void ShowDropLine(TaskItem item, int mouse)
    {
        var others = _cards.FindAll(c => c.Item.Id != item.Id);
        int at = others.FindIndex(c => mouse < c.Top + c.Height / 2);
        at = Core.SortRules.Allowed(others.ConvertAll(c => (Core.Priority)c.Item.Priority), (Core.Priority)item.Priority,
            at < 0 ? others.Count : at, free: Status == CardStatus.Done && !IsDailyList);
        _dropBefore = at < others.Count ? others[at].Item.Id : null;
        if (_dropLine is null)
        {
            _host.Controls.Add(_dropLine = new Panel { BackColor = Theme.Accent, Height = Dp(2), Enabled = false });
            _dropLine.BringToFront();
        }
        int y = at < others.Count ? others[at].Top - Dp(5) : others.Count > 0 ? others[^1].Bottom + Dp(3) : 0;
        _dropLine.SetBounds(0, Math.Max(0, y), _host.ClientSize.Width, Dp(2));
    }

    private void EndDrop()
    {
        Highlight(false);
        _dropLine?.Dispose();
        _dropLine = null;
    }

    private void OnDragLeave(object? sender, EventArgs e)
    {
        // Moving between this column's own child controls also raises DragLeave.
        if (!ClientRectangle.Contains(PointToClient(Cursor.Position))) EndDrop();
    }

    private void OnDragDrop(object? sender, DragEventArgs e)
    {
        EndDrop();
        if (CanDrop) CardDropped?.Invoke(DragContext.Item!, Status, _dropBefore);
    }

    private void Highlight(bool on)
    {
        if (_highlight == on) return;
        _highlight = on;
        Invalidate();
    }

    private void AutoScrollWhileDragging(Point point)
    {
        int edge = Dp(30), step = Dp(18);
        int current = -_host.AutoScrollPosition.Y;
        if (point.Y < edge)
            _host.AutoScrollPosition = new Point(0, Math.Max(0, current - step));
        else if (point.Y > _host.ClientSize.Height - edge)
            _host.AutoScrollPosition = new Point(0, current + step);
    }

    // ---- Painting -----------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Gfx.RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), Dp(10));
        using var fill = new SolidBrush(Theme.Column);
        using var pen = new Pen(_highlight ? Theme.DropBorder : Theme.ColumnBorder, _highlight ? Dp(2) : 1);
        g.FillPath(fill, path);
        g.DrawPath(pen, path);
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        EmptyAreaClicked?.Invoke();
    }

    // ---- Header -------------------------------------------------------------

    private sealed class HeaderBar : Control
    {
        private const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix;
        private readonly string _title;
        private int _count;

        public HeaderBar(string title)
        {
            _title = title;
            SetStyle(Gfx.PaintStyles, true);
            BackColor = Theme.Column;
        }

        [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
        public int Count
        {
            get => _count;
            set
            {
                _count = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int lineHeight = LogicalToDeviceUnits(2);
            using (var accent = new SolidBrush(Theme.Accent))
                g.FillRectangle(accent, 0, Height - lineHeight, Width, lineHeight);

            string count = _count.ToString();
            var size = TextRenderer.MeasureText(count, Theme.Small, new Size(int.MaxValue, int.MaxValue), Flags);
            int pillHeight = size.Height + LogicalToDeviceUnits(2);
            int pillWidth = Math.Max(pillHeight, size.Width + LogicalToDeviceUnits(14));
            var pill = new Rectangle(Width - pillWidth, (Height - lineHeight - pillHeight) / 2, pillWidth, pillHeight);

            using (var path = Gfx.RoundRect(pill, pillHeight / 2))
            using (var brush = new SolidBrush(Theme.Line))
                g.FillPath(brush, path);

            TextRenderer.DrawText(g, count, Theme.Small, pill, Theme.TextDim,
                Flags | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            var titleBounds = new Rectangle(LogicalToDeviceUnits(2), 0,
                Math.Max(0, Width - pillWidth - LogicalToDeviceUnits(8)), Height - lineHeight);
            TextRenderer.DrawText(g, _title, Theme.Header, titleBounds, Theme.Text,
                Flags | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
        }
    }
}
