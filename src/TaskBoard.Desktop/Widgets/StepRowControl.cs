using TaskBoard.Core.ViewModels;

namespace TaskBoard.Widgets;

/// <summary>One step in the card view: grip, tick box, version, text, Scope or Code, a Prompt button when it has one, and a menu. The prompt opens below.</summary>
internal sealed class StepRowControl : Control
{
    private readonly WrapText _text;
    private readonly WrapText? _version, _kind;
    private readonly Color _textColor;
    private readonly DarkCheckBox? _tick;
    private readonly RoundedButton? _promptButton;
    private readonly RoundedButton _more;
    private readonly TextBox? _prompt;
    private readonly RoundedButton? _copy;
    private readonly RoundedButton? _edit;
    private readonly RoundedButton? _run;
    private readonly WrapText? _note;

    // Autorun
    private readonly RoundedButton? _autorun, _send;
    private readonly WrapText? _runLine, _runError, _runNote;
    private readonly TextBox? _talk, _answer;
    private readonly DarkCheckBox? _allow;

    public event Action<bool>? Ticked;
    public event Action? PromptToggled;
    public event Action? EditRequested;
    /// <summary>True asks for a new Claude tab.</summary>
    public event Action<bool>? RunRequested;

    public event Action? AutorunRequested;
    public event Action? StopRequested;
    public event Action? AnswerSent;

    /// <summary>The menu button was used; the argument is the control to show the menu under.</summary>
    public event Action<Control>? MenuRequested;

    public StepRowControl(StepRow step)
    {
        Step = step;
        SetStyle(Gfx.PaintStyles, true);
        BackColor = Theme.Window;

        Grip = new StepGrip { AccessibleName = $"Drag {step.Text}" };
        Controls.Add(Grip);
        if (step.CanTick)
        {
            _tick = new DarkCheckBox
            {
                Checked = step.Done, AccessibleName = step.Text, AccessibleRole = AccessibleRole.CheckButton,
                BackColor = Theme.Window
            };
            _tick.CheckedChanged += (_, _) => Ticked?.Invoke(_tick.Checked);
            Controls.Add(_tick);
        }
        _textColor = step.Done ? Theme.TextDisabled : Theme.Text;
        _text = new WrapText(step.Text, Theme.Body, _textColor) { Strikeout = step.Done };
        Controls.Add(_text);
        if (step.HasVersion) Controls.Add(_version = new WrapText(step.Version, Theme.Body, Theme.TextMuted));
        if (step.HasKind) Controls.Add(_kind = new WrapText(step.KindText, Theme.Small, Theme.TextMuted));

        if (step.HasPrompt)
        {
            string state = step.PromptLabel;
            _promptButton = Button(state, state == "Prompt" ? $"Prompt for {step.Text}" : $"{state} prompt for {step.Text}", () => PromptToggled?.Invoke());
            _promptButton.Primary = step.IsExpanded;
        }
        _more = Button("...", $"Actions for {step.Text}", () => { });
        _more.Click += (_, _) => MenuRequested?.Invoke(_more);

        if (!step.ShowPrompt) return;
        _prompt = new TextBox
        {
            Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Field, ForeColor = Theme.TextSoft, Text = step.Prompt.ReplaceLineEndings("\r\n"),
            AccessibleName = "Prompt"
        };
        _prompt.HandleCreated += (_, _) => Theme.ApplyControlTheme(_prompt, "DarkMode_Explorer");
        Controls.Add(_prompt);
        _copy = Button("Copy", "Copy prompt", Copy);
        _edit = Button("Edit", "Edit prompt", () => EditRequested?.Invoke());
        if (step.CanTick)
        {
            _run = Button("Run", "Run prompt in Claude Code", () => RunRequested?.Invoke(false));
            _run.Primary = true;
            _run.AddNewTabMenu(() => RunRequested?.Invoke(true));
            if (step.IsActive) _autorun = Button("Stop", "Stop the autorun", () => StopRequested?.Invoke());
            else if (step.CanAutorun) _autorun = Button("Autorun", "Run prompt in the background", () => AutorunRequested?.Invoke());
        }
        string note = step.IsQueued ? "Queued from your phone" : step.LastRunText;
        if (note.Length > 0) Controls.Add(_note = new WrapText(note, Theme.Small, Theme.TextDim));

        if (!step.HasRun) return;
        Controls.Add(_runLine = new WrapText(step.RunLine, Theme.CardTitle, Theme.TextMuted));
        if (step.RunError.Length > 0) Controls.Add(_runError = new WrapText(step.RunError, Theme.Body, Theme.Error));
        if (step.Messages.Count > 0)
        {
            _talk = new TextBox
            {
                Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle,
                BackColor = Theme.Field, ForeColor = Theme.TextSoft, AccessibleName = "Conversation",
                Text = string.Join("\n\n", step.Messages.Select(m => $"{(m.FromClaude ? "Claude" : "You")}:\n{m.Text}")).ReplaceLineEndings("\r\n")
            };
            _talk.HandleCreated += (_, _) => Theme.ApplyControlTheme(_talk, "DarkMode_Explorer");
            Controls.Add(_talk);
        }
        if (step.RunNote.Length > 0) Controls.Add(_runNote = new WrapText(step.RunNote, Theme.Small, Theme.TextDim));
        if (!step.CanAnswer) return;
        _answer = new TextBox
        {
            Multiline = true, AcceptsReturn = true, ScrollBars = ScrollBars.Vertical, BorderStyle = BorderStyle.FixedSingle,
            BackColor = Theme.Field, ForeColor = Theme.Text, MaxLength = Core.Limits.Prompt, PlaceholderText = "Answer Claude (Ctrl+Enter sends it)",
            AccessibleName = "Answer", Text = step.Answer
        };
        _answer.TextChanged += (_, _) => step.Answer = _answer.Text;
        _answer.HandleCreated += (_, _) => Theme.ApplyControlTheme(_answer, "DarkMode_Explorer");
        _answer.KeyDown += (_, e) =>
        {
            if (e.KeyData != (Keys.Control | Keys.Enter)) return;
            e.SuppressKeyPress = true;
            AnswerSent?.Invoke();
        };
        Controls.Add(_answer);
        if (step.AsksForEdits)
        {
            _allow = new DarkCheckBox
            {
                Text = "Allow edits", Checked = step.AllowEdits, AccessibleName = "Allow edits", AccessibleRole = AccessibleRole.CheckButton,
                BackColor = Theme.Window
            };
            _allow.CheckedChanged += (_, _) => step.AllowEdits = _allow.Checked;
            Controls.Add(_allow);
        }
        _send = Button("Send", "Send the answer", () => AnswerSent?.Invoke());
        _send.Primary = true;
    }

    public StepRow Step { get; }
    public StepGrip Grip { get; }

    /// <summary>While it is dragged.</summary>
    public void SetDimmed(bool dimmed)
    {
        _text.ForeColor = dimmed ? Theme.CardBorder : _textColor;
        foreach (Control control in Controls)
            if (control != Grip && control is not WrapText) control.Enabled = !dimmed;
    }

    /// <summary>Where the cursor is in the answer, or null when that is not being typed.</summary>
    public int? AnswerCursor => _answer is { Focused: true } ? _answer.SelectionStart : null;

    public void FocusAnswer(int cursor)
    {
        if (_answer is null) { FocusTick(); return; }
        _answer.Focus();
        _answer.Select(cursor, 0);
    }

    public void FocusTick() => (_tick as Control ?? _more).Focus();

    private int Dp(int value) => LogicalToDeviceUnits(value);

    private RoundedButton Button(string text, string name, Action click)
    {
        var button = new RoundedButton
        {
            Text = text, AccessibleName = name, AccessibleRole = AccessibleRole.PushButton, BackColor = Theme.Window
        };
        button.Click += (_, _) => click();
        Controls.Add(button);
        return button;
    }

    private void Copy()
    {
        try
        {
            Clipboard.SetText(Step.Prompt.ReplaceLineEndings("\r\n"));
            _copy!.Text = "Copied";
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            _copy!.Text = "Try again"; // another program holds the clipboard
        }
        _copy.Invalidate();
    }

    /// <summary>Places everything for this width and sets the height to fit.</summary>
    public void Arrange(int width)
    {
        int line = Dp(24), gap = Dp(6), tick = Dp(16), left = tick + (_tick is null ? 0 : Dp(26)), right = width;
        Grip.SetBounds(0, 0, Dp(12), line);
        _more.SetBounds(right -= Dp(30), 0, Dp(30), line);
        if (_promptButton is not null) _promptButton.SetBounds(right -= Dp(60) + gap, 0, Dp(60), line);
        _tick?.SetBounds(tick, 0, Dp(20), line);

        int top = Dp(4);
        if (_kind is not null) _kind.SetBounds(right -= _kind.NaturalWidth + gap, top + Dp(1), _kind.NaturalWidth, _kind.HeightFor(int.MaxValue));
        int indent = left; // the prompt below stays in line with the version
        if (_version is not null)
        {
            _version.SetBounds(left, top, _version.NaturalWidth, _version.HeightFor(int.MaxValue));
            left += _version.Width + gap;
        }
        int textWidth = right - gap - left, textHeight = _text.HeightFor(textWidth);
        _text.SetBounds(left, top, textWidth, textHeight);
        left = indent;
        int y = Math.Max(line, top + textHeight + Dp(2));
        if (_prompt is not null)
        {
            y += gap;
            _prompt.SetBounds(left, y, width - left, Dp(130));
            y += _prompt.Height + gap;
            int x = width;
            _run?.SetBounds(x -= Dp(60), y, Dp(60), line);
            if (_run is not null) x -= gap;
            _autorun?.SetBounds(x -= Dp(66), y, Dp(66), line);
            if (_autorun is not null) x -= gap;
            _edit!.SetBounds(x -= Dp(60), y, Dp(60), line);
            _copy!.SetBounds(x -= Dp(76) + gap, y, Dp(76), line);
            bool below = _note is not null && x - gap - left < _note.NaturalWidth; // a narrow window
            if (!below) _note?.SetBounds(left, y + Dp(4), Math.Max(0, x - gap - left), Dp(18));
            y += line;
            if (below) Under(_note, Dp(4));
            Under(_runLine, Dp(10));
            Under(_runError, Dp(4));
            if (_talk is not null)
            {
                int inner = width - left - SystemInformation.VerticalScrollBarWidth - Dp(8);
                int height = TextRenderer.MeasureText(_talk.Text, _talk.Font, new Size(inner, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix).Height;
                _talk.SetBounds(left, y += gap, width - left, Math.Clamp(height + Dp(10), Dp(48), Dp(220)));
                y += _talk.Height;
            }
            Under(_runNote, Dp(6));
            if (_answer is not null)
            {
                _answer.SetBounds(left, y += Dp(8), width - left, Dp(54));
                y += _answer.Height + gap;
                _allow?.SetBounds(left, y, Dp(120), line);
                _send!.SetBounds(width - Dp(60), y, Dp(60), line);
                y += line;
            }
        }
        Size = new Size(width, y);

        void Under(WrapText? text, int space)
        {
            if (text is null) return;
            text.SetBounds(left, y += space, width - left, text.HeightFor(width - left));
            y += text.Height;
        }
    }
}
