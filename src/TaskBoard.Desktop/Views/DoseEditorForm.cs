using TaskBoard.Core;
using TaskBoard.Core.ViewModels;
using TaskBoard.Widgets;

namespace TaskBoard.Views;

/// <summary>Corrects one dose: taken, skipped or missed, the time it was taken, or removes it.</summary>
internal sealed class DoseEditorForm : Form
{
    /// <param name="dose">Null when the dose has gone meanwhile.</param>
    public static void Show(IWin32Window owner, DoseEditorViewModel? dose)
    {
        if (dose is null) return;
        using var form = new DoseEditorForm(dose);
        form.ShowDialog(owner);
    }

    private DoseEditorForm(DoseEditorViewModel dose)
    {
        Text = "Dose";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(400), Dp(270));

        Label Line(string text, Font font, Color color, int after) => new()
        {
            Text = text, AutoSize = true, MaximumSize = new Size(Dp(364), 0), Font = font, ForeColor = color, UseMnemonic = false,
            Margin = new Padding(0, 0, 0, after)
        };

        var states = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 0, 0, Dp(10)), Visible = dose.CanChooseState };
        var buttons = new List<(RoundedButton Button, DoseState State)>();
        foreach (var state in new[] { DoseState.Taken, DoseState.Skipped, DoseState.Missed })
        {
            var button = new RoundedButton
            {
                Text = state.ToString(), Width = Dp(100), Margin = new Padding(0, 0, Dp(8), 0), AccessibleName = state.ToString(),
                AccessibleRole = AccessibleRole.RadioButton
            };
            button.Click += (_, _) => dose.State = state;
            buttons.Add((button, state));
            states.Controls.Add(button);
        }

        var date = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom, CustomFormat = "ddd d MMM yyyy", Width = Dp(170), Value = dose.Date ?? DateTime.Today,
            AccessibleName = "Day it was taken", Margin = new Padding(0, 0, Dp(8), 0)
        };
        date.ValueChanged += (_, _) => dose.Date = date.Value.Date;
        var time = new TimeBox(dose.At, "Time it was taken") { Width = Dp(110), Margin = Padding.Empty };
        time.ValueChanged += () => dose.At = time.Value;
        var when = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        when.Controls.Add(date);
        when.Controls.Add(time);
        var whenCaption = Line("Taken at", Theme.Body, Theme.TextMuted, Dp(4));
        var error = Line("", Theme.Body, Theme.Error, 0);
        error.Margin = new Padding(0, Dp(8), 0, 0);
        time.TextChanged += (_, _) => error.Text = "";

        var remove = new RoundedButton { Text = "Remove this entry...", Width = Dp(150), Margin = Padding.Empty, Visible = dose.CanRemove };
        remove.Click += (_, _) =>
        {
            if (MessageBox.Show(this, "Remove this entry?\n\nIf the dose can still be taken, it waits for an answer again. Your stock is corrected.", "Task Board",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            dose.Remove();
            DialogResult = DialogResult.OK;
        };
        var save = new RoundedButton { Text = "Save", Primary = true, Width = Dp(80), Margin = new Padding(Dp(8), 0, 0, 0), Anchor = AnchorStyles.Right };
        save.Click += (_, _) =>
        {
            if (dose.IsTaken && time.IsUnclear) { error.Text = TimeBox.Unclear; time.Focus(); return; }
            var result = dose.Save();
            error.Text = dose.Error;
            if (result == SaveResult.Invalid) return;
            if (result == SaveResult.DeletedElsewhere)
                MessageBox.Show(this, "This was removed on another device, so nothing was saved.", "Task Board");
            DialogResult = DialogResult.OK;
        };
        var cancel = new RoundedButton { Text = "Cancel", Width = Dp(80), Margin = Padding.Empty, Anchor = AnchorStyles.Right, DialogResult = DialogResult.Cancel };
        var bar = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Height = Dp(30), Margin = Padding.Empty };
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        bar.Controls.Add(remove, 0, 0);
        bar.Controls.Add(cancel, 1, 0);
        bar.Controls.Add(save, 2, 0);

        Control[] parts = [Line(dose.Title, Theme.CardTitle, Theme.Text, Dp(2)), Line(dose.Subtitle, Theme.Body, Theme.TextMuted, Dp(14)), states, whenCaption, when, error, bar];
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = parts.Length, Padding = new Padding(Dp(18)) };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < parts.Length; i++)
        {
            root.RowStyles.Add(i == parts.Length - 2 ? new RowStyle(SizeType.Percent, 100)
                : i == parts.Length - 1 ? new RowStyle(SizeType.Absolute, Dp(30)) : new RowStyle(SizeType.AutoSize));
            root.Controls.Add(parts[i], 0, i);
        }
        Controls.Add(root);
        AcceptButton = save;
        CancelButton = cancel;

        void Show()
        {
            foreach (var (button, state) in buttons)
            {
                button.Primary = dose.State == state;
                button.AccessibleDescription = button.Primary ? "Chosen" : "";
                button.Invalidate();
            }
            whenCaption.Visible = when.Visible = dose.IsTaken;
        }
        dose.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(DoseEditorViewModel.State)) Show(); };
        Show();
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
    }
}

/// <summary>Asks how many the person got, to add to what is left.</summary>
internal sealed class RefillForm : Form
{
    /// <param name="add">False when the text is not a usable number.</param>
    public RefillForm(string name, Func<string, bool> add)
    {
        Text = "Refilled";
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        ClientSize = new Size(Dp(360), Dp(190));

        Label Line(string text, Font font, Color color) => new()
        {
            Text = text, AutoSize = true, MaximumSize = new Size(Dp(324), 0), Font = font, ForeColor = color, UseMnemonic = false, Margin = new Padding(0, 0, 0, Dp(6))
        };
        var amount = new TextBox
        {
            Width = Dp(110), MaxLength = 8, BackColor = Theme.Field, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle,
            AccessibleName = "How many did you get?", Margin = Padding.Empty
        };
        var error = Line("", Theme.Body, Theme.Error);
        error.Margin = new Padding(0, Dp(6), 0, 0);
        amount.TextChanged += (_, _) => error.Text = "";
        var save = new RoundedButton { Text = "Add", Primary = true, Width = Dp(80), Margin = new Padding(Dp(8), 0, 0, 0) };
        save.Click += (_, _) =>
        {
            if (add(amount.Text)) DialogResult = DialogResult.OK;
            else error.Text = "Enter a number, such as 28.";
        };
        var cancel = new RoundedButton { Text = "Cancel", Width = Dp(80), Margin = Padding.Empty, DialogResult = DialogResult.Cancel };
        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = Dp(30), FlowDirection = FlowDirection.RightToLeft, WrapContents = false, Margin = Padding.Empty };
        bar.Controls.Add(save);
        bar.Controls.Add(cancel);

        var root = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        root.Controls.AddRange([Line(name, Theme.CardTitle, Theme.Text), Line("How many did you get? They are added to what is left.", Theme.Body, Theme.TextMuted), amount, error]);
        Padding = new Padding(Dp(18));
        Controls.Add(root);
        Controls.Add(bar);
        AcceptButton = save;
        CancelButton = cancel;
        ActiveControl = amount;
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        Theme.ApplyDarkTitleBar(Handle);
    }
}
