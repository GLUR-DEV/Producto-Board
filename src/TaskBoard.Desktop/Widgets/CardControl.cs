using GitHubRepo = TaskBoard.Core.GitHubRepo;
using System.ComponentModel;
using System.Drawing.Drawing2D;
using TaskBoard.Models;

namespace TaskBoard.Widgets;

/// <summary>Holds the card currently being dragged (drags never leave this process).</summary>
internal static class DragContext
{
    public static event Action? Ended;

    public static void End()
    {
        Item = null;
        Ended?.Invoke();
    }

    public static TaskItem? Item { get; set; }
}

/// <summary>
/// A rounded card: grip, category, title, description, resource links, GitHub link, project folder, Git info,
/// steps done, priority label and date.
/// Its height always follows from its width and its text.
/// </summary>
internal sealed class CardControl : Control
{
    private const TextFormatFlags Flags =
        TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.Top;

    private readonly record struct Metrics(
        Rectangle Category, Rectangle Title, Rectangle Description,
        Rectangle[] Links, Rectangle Toggle, Rectangle GitHub, Rectangle Folder,
        Rectangle Git, Rectangle Steps, Rectangle Pill, Rectangle Date, int Height);

    /// <summary>The clickable parts of a card: the GitHub link, the project folder, a resource link (by index) or the +N toggle.</summary>
    private enum Part { None, GitHub, Folder, Resource, Toggle }

    private readonly record struct Target(Part Part, int Index = 0);

    private bool _selected;
    private bool _hover;
    private bool _dragSource;
    private bool _mouseDown;
    private bool _linksExpanded;      // the +N toggle: show every resource link, not just the first
    private Target _pressed;          // the link the mouse went down on (opened on mouse up)
    private Target _hoverTarget;      // the link the mouse is over
    private Point _downPoint;
    private Metrics? _cache;
    private int _cacheWidth = -1;

    public event Action<TaskItem>? CardSelected;

    /// <summary>The card was clicked: not one of its links, and not the start of a drag.</summary>
    public event Action<TaskItem>? ViewRequested;

    /// <summary>Raised after the card changed height by itself (the +N toggle), so its column can lay out again.</summary>
    public event Action? HeightChanged;

    public CardControl(TaskItem item)
    {
        Item = item;
        SetStyle(Gfx.PaintStyles, true);
        BackColor = Theme.Column;
        Margin = new Padding(0, 0, 0, Dp(8));
        Width = Dp(200);
    }

    public TaskItem Item { get; }

    /// <summary>True for a card in the daily task list: it shows "Daily" in place of a due date.</summary>
    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool DailyTemplate { get; set; }

    [Browsable(false), DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool IsSelected
    {
        get => _selected;
        set
        {
            if (_selected == value) return;
            _selected = value;
            Invalidate();
        }
    }

    /// <summary>Call after the underlying item was edited.</summary>
    public void UpdateFromItem()
    {
        _cache = null;
        int height = GetMetrics(Width).Height;
        if (height != Height) Height = height;
        Invalidate();
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        // The height always follows from the width and the text.
        if (Item is not null)
            height = GetMetrics(width).Height;
        base.SetBoundsCore(x, y, width, height, specified);
    }

    // ---- Layout -------------------------------------------------------------

    private static int LineHeight(Font font) =>
        TextRenderer.MeasureText("Ag", font, new Size(int.MaxValue, int.MaxValue), Flags).Height;

    private static int TextWidth(string text, Font font) =>
        TextRenderer.MeasureText(text, font, new Size(int.MaxValue, int.MaxValue), Flags).Width;

    private Metrics GetMetrics(int width)
    {
        if (_cache is { } cached && _cacheWidth == width) return cached;
        var metrics = Compute(width);
        _cache = metrics;
        _cacheWidth = width;
        return metrics;
    }

    private Metrics Compute(int width)
    {
        int padH = Dp(10);
        int padV = Dp(8);
        int left = padH + Dp(14);                       // room for the grip
        int contentWidth = Math.Max(Dp(40), width - left - padH);
        int y = padV;

        var category = Rectangle.Empty;
        if (!string.IsNullOrWhiteSpace(Item.Category))
        {
            int height = LineHeight(Theme.Small);
            category = new Rectangle(left, y, contentWidth, height);
            y += height + Dp(2);
        }

        int titleHeight = LineHeight(Theme.CardTitle);
        var title = new Rectangle(left, y, contentWidth, titleHeight);
        y += titleHeight + Dp(2);

        var description = Rectangle.Empty;
        if (!string.IsNullOrWhiteSpace(Item.Description))
        {
            int lineHeight = LineHeight(Theme.Body);
            int full = TextRenderer.MeasureText(
                Item.Description, Theme.Body, new Size(contentWidth, int.MaxValue),
                Flags | TextFormatFlags.WordBreak).Height;
            int height = Math.Min(full, lineHeight * 3);     // at most three lines
            description = new Rectangle(left, y, contentWidth, height);
            y += height + Dp(4);
        }

        // Resource links: only the first one, then +N to show the rest.
        var linkRects = new List<Rectangle>();
        var toggle = Rectangle.Empty;
        var links = Item.Resources;
        if (links.Count > 0)
        {
            int height = LineHeight(Theme.Body);
            int extra = links.Count - 1;
            bool expanded = _linksExpanded && extra > 0;
            int toggleWidth = extra > 0 ? TextWidth(ToggleText(extra, expanded), Theme.Small) + Dp(6) : 0;
            int gap = extra > 0 ? Dp(6) : 0;
            int firstWidth = Math.Min(TextWidth(ResourceOpener.DisplayText(links[0]), Theme.Body),
                Math.Max(Dp(20), contentWidth - toggleWidth - gap));
            linkRects.Add(new Rectangle(left, y, firstWidth, height));
            if (extra > 0)
                toggle = new Rectangle(left + firstWidth + gap, y, toggleWidth, height);
            y += height + Dp(2);

            if (expanded)
            {
                for (int i = 1; i < links.Count; i++)
                {
                    int rowWidth = Math.Min(contentWidth, TextWidth(ResourceOpener.DisplayText(links[i]), Theme.Body));
                    linkRects.Add(new Rectangle(left, y, rowWidth, height));
                    y += height + Dp(2);
                }
            }
            y += Dp(2);
        }

        var gitHub = Rectangle.Empty;
        if (!string.IsNullOrWhiteSpace(Item.GitHub))
        {
            int height = LineHeight(Theme.Body);
            int textWidth = Math.Min(contentWidth, TextWidth(Item.GitHub.Trim(), Theme.Body));
            gitHub = new Rectangle(left, y, textWidth, height);
            y += height + Dp(4);
        }

        var folder = Rectangle.Empty;
        if (Item.Folder.Length > 0)
        {
            int height = LineHeight(Theme.Body);
            int textWidth = Math.Min(contentWidth, TextWidth(Item.Folder, Theme.Body));
            folder = new Rectangle(left, y, textWidth, height);
            y += height + Dp(4);
        }

        var git = Rectangle.Empty;
        if (Item.Git is not null)
        {
            int height = LineHeight(Theme.Small);
            git = new Rectangle(left, y, contentWidth, height);
            y += height + Dp(4);
        }

        var steps = Rectangle.Empty;
        if (Item.StepsText.Length > 0)
        {
            int height = LineHeight(Theme.Small);
            steps = new Rectangle(left, y, contentWidth, height);
            y += height + Dp(4);
        }

        y += Dp(2);

        int labelWidth = TextWidth(Item.Priority.ToString(), Theme.Small);
        int pillHeight = LineHeight(Theme.Small) + Dp(3);
        var pill = new Rectangle(left, y, labelWidth + Dp(16), pillHeight);
        int dateLeft = pill.Right + Dp(8);
        var date = new Rectangle(dateLeft, y, Math.Max(0, left + contentWidth - dateLeft), pillHeight);

        return new Metrics(category, title, description, linkRects.ToArray(), toggle, gitHub, folder, git, steps, pill, date,
            y + pillHeight + padV);
    }

    private static string ToggleText(int extra, bool expanded) => expanded ? "less" : $"+{extra}";

    private string DateText
    {
        get
        {
            if (DailyTemplate) return "Daily";
            if (Item.Status == CardStatus.Done)
                return $"Done {(Item.CompletedDate ?? Item.DueDate):dd MMM yyyy}";
            if (Item.DailySourceId is not null) return "Daily";
            // A same day card is "Due today" on the day it was created and shows the normal date afterwards.
            if (Item.IsSameDay && Item.DueDate.Date == DateTime.Today)
                return "Due today";
            if (IsOverdue) return $"Overdue {Item.DueDate:dd MMM yyyy}";
            return $"Due {Item.DueDate:dd MMM yyyy}";
        }
    }

    /// <summary>A TODO or DOING card whose due date is before today. Daily tasks, their cards and DONE cards never are.</summary>
    private bool IsOverdue => !DailyTemplate && Item.DailySourceId is null && Item.Status != CardStatus.Done && Item.DueDate.Date < DateTime.Today;

    private bool HasValidLink => GitHubRepo.IsValid(Item.GitHub.Trim());

    private bool HasValidFolder => ResourceOpener.IsPath(Item.Folder);

    /// <summary>True when the resource is a web link or a file/folder path (only the text is checked, never the disk).</summary>
    private bool ResourceIsValid(int index) => ResourceOpener.IsValidTarget(Item.Resources[index].Url);

    /// <summary>The clickable part under the point (a GitHub link or project folder only counts when it is valid).</summary>
    private Target HitTest(Point point)
    {
        var m = GetMetrics(Width);
        for (int i = 0; i < m.Links.Length; i++)
        {
            if (m.Links[i].Contains(point) && ResourceIsValid(i))
                return new Target(Part.Resource, i);
        }
        if (!m.Toggle.IsEmpty && m.Toggle.Contains(point))
            return new Target(Part.Toggle);
        if (HasValidLink && !m.GitHub.IsEmpty && m.GitHub.Contains(point))
            return new Target(Part.GitHub);
        if (HasValidFolder && !m.Folder.IsEmpty && m.Folder.Contains(point))
            return new Target(Part.Folder);
        return default;
    }

    // ---- Painting -----------------------------------------------------------

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var m = GetMetrics(Width);

        Color fill = _dragSource ? Theme.CardGhost : _hover ? Theme.CardHover : Theme.Card;
        Color border = _selected ? Theme.Accent : Theme.CardBorder;

        using (var path = Gfx.RoundRect(new Rectangle(0, 0, Width - 1, Height - 1), Dp(8)))
        using (var brush = new SolidBrush(fill))
        using (var pen = new Pen(border, _selected ? 1.5f : 1f))
        {
            g.FillPath(brush, path);
            g.DrawPath(pen, path);
        }

        // Grip: 2 x 3 dots
        using (var gripBrush = new SolidBrush(Theme.Grip))
        {
            int dot = Math.Max(2, Dp(3));
            int gap = Dp(5);
            int gx = Dp(10);
            int gy = (Height - (2 * gap + dot)) / 2;
            for (int row = 0; row < 3; row++)
                for (int col = 0; col < 2; col++)
                    g.FillEllipse(gripBrush, gx + col * gap, gy + row * gap, dot, dot);
        }

        if (!m.Category.IsEmpty)
            TextRenderer.DrawText(g, Item.Category.ToUpperInvariant(), Theme.Small, m.Category, Theme.TextDim,
                Flags | TextFormatFlags.EndEllipsis);

        TextRenderer.DrawText(g, Item.Title, Theme.CardTitle, m.Title, Theme.Text,
            Flags | TextFormatFlags.EndEllipsis);

        if (!m.Description.IsEmpty)
            TextRenderer.DrawText(g, Item.Description, Theme.Body, m.Description, Theme.TextMuted,
                Flags | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);

        for (int i = 0; i < m.Links.Length; i++)
        {
            bool valid = ResourceIsValid(i);
            bool hot = valid && _hoverTarget == new Target(Part.Resource, i);
            TextRenderer.DrawText(g, ResourceOpener.DisplayText(Item.Resources[i]),
                hot ? Theme.BodyUnderline : Theme.Body, m.Links[i],
                valid ? Theme.Accent : Theme.TextDim,
                Flags | TextFormatFlags.EndEllipsis);
        }

        if (!m.Toggle.IsEmpty)
        {
            bool expanded = _linksExpanded && Item.Resources.Count > 1;
            bool hot = _hoverTarget.Part == Part.Toggle;
            TextRenderer.DrawText(g, ToggleText(Item.Resources.Count - 1, expanded), Theme.Small, m.Toggle,
                hot ? Theme.Accent : Theme.TextDim,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter);
        }

        if (!m.GitHub.IsEmpty)
        {
            bool link = HasValidLink;
            TextRenderer.DrawText(g, Item.GitHub.Trim(),
                link && _hoverTarget.Part == Part.GitHub ? Theme.BodyUnderline : Theme.Body, m.GitHub,
                link ? Theme.Accent : Theme.TextDim,
                Flags | TextFormatFlags.EndEllipsis);
        }

        if (!m.Folder.IsEmpty)
        {
            bool link = HasValidFolder;
            // A long path loses its middle, so the drive and the last folder stay readable
            TextRenderer.DrawText(g, Item.Folder,
                link && _hoverTarget.Part == Part.Folder ? Theme.BodyUnderline : Theme.Body, m.Folder,
                link ? Theme.Accent : Theme.TextDim,
                Flags | TextFormatFlags.SingleLine | TextFormatFlags.PathEllipsis);
        }

        if (Item.Git is { } git && !m.Git.IsEmpty)
        {
            // A long branch name is cut, so the tag and the changes stay readable
            int branchWidth = Math.Min(TextWidth(git.Branch, Theme.Small),
                Math.Max(Dp(30), m.Git.Width - TextWidth(git.Rest, Theme.Small)));
            TextRenderer.DrawText(g, git.Branch, Theme.Small, m.Git with { Width = branchWidth }, Theme.TextDim,
                Flags | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, git.Rest, Theme.Small,
                new Rectangle(m.Git.Left + branchWidth, m.Git.Top, Math.Max(0, m.Git.Width - branchWidth), m.Git.Height),
                Theme.TextDim, Flags | TextFormatFlags.EndEllipsis);
        }

        if (!m.Steps.IsEmpty)
            TextRenderer.DrawText(g, Item.StepsText, Theme.Small, m.Steps, Theme.TextDim, Flags);

        using (var pillPath = Gfx.RoundRect(m.Pill, m.Pill.Height / 2))
        using (var pillBrush = new SolidBrush(Theme.PriorityFill(Item.Priority)))
            g.FillPath(pillBrush, pillPath);

        TextRenderer.DrawText(g, Item.Priority.ToString(), Theme.Small, m.Pill,
            Theme.PriorityText(Item.Priority),
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

        TextRenderer.DrawText(g, DateText, Theme.Small, m.Date, IsOverdue ? Theme.Error : Theme.TextDim,
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
    }

    // ---- Mouse: select, open link, view and drag ----------------------------

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        _hover = true;
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = false;
        _hoverTarget = default;
        Cursor = Cursors.Default;
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        CardSelected?.Invoke(Item);
        if (e.Button != MouseButtons.Left) return;

        var hit = HitTest(e.Location);
        if (hit.Part != Part.None)
        {
            _pressed = hit;                   // acts on mouse up; never starts a drag
            return;
        }
        _mouseDown = true;
        _downPoint = e.Location;
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        bool clicked = _mouseDown && e.Button == MouseButtons.Left && ClientRectangle.Contains(e.Location);
        _mouseDown = false;
        if (_pressed.Part != Part.None)
        {
            var pressed = _pressed;
            _pressed = default;
            if (e.Button == MouseButtons.Left && HitTest(e.Location) == pressed)
                Activate(pressed);
        }
        else if (clicked) ViewRequested?.Invoke(Item);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        var target = HitTest(e.Location);
        if (target != _hoverTarget)
        {
            _hoverTarget = target;
            Cursor = target.Part != Part.None ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }

        if (!_mouseDown || e.Button != MouseButtons.Left) return;

        var drag = SystemInformation.DragSize;
        if (Math.Abs(e.X - _downPoint.X) < drag.Width && Math.Abs(e.Y - _downPoint.Y) < drag.Height)
            return;

        _mouseDown = false;
        BeginDrag();
    }

    private void Activate(Target target)
    {
        switch (target.Part)
        {
            case Part.Toggle:
                ToggleLinks();
                break;
            case Part.Resource:
                LinkActions.OpenResource(FindForm(), Item.Resources[target.Index].Url);
                break;
            case Part.GitHub:
                LinkActions.OpenRepo(FindForm(), Item.GitHub.Trim());
                break;
            case Part.Folder:
                LinkActions.OpenResource(FindForm(), Item.Folder);
                break;
        }
    }

    /// <summary>The +N button: show every resource link, or go back to just the first.</summary>
    private void ToggleLinks()
    {
        _linksExpanded = !_linksExpanded;
        _hoverTarget = default;
        UpdateFromItem();
        HeightChanged?.Invoke();
    }

    private void BeginDrag()
    {
        if (DailyTemplate) return;
        DragContext.Item = Item;
        _dragSource = true;
        Invalidate();
        try
        {
            DoDragDrop(Item.Title, DragDropEffects.Move);
        }
        finally
        {
            DragContext.End();
            _dragSource = false;
            if (!IsDisposed) Invalidate();
        }
    }
}
