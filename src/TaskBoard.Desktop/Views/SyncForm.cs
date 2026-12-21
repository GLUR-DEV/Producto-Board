using QRCoder;
using TaskBoard.Models;

namespace TaskBoard.Views;

/// <summary>File > Sync: server, Tailscale, pairing, phones and activity.</summary>
internal sealed class SyncForm : Form
{
    private readonly ServerController _server;
    private readonly DesktopSettings _settings;
    private readonly FlowLayoutPanel _body = new()
    {
        Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true
    };
    private readonly CheckBox _on = new() { Text = "Sync server on", AutoSize = true };
    private readonly NumericUpDown _port = new() { Minimum = 1024, Maximum = 65535 };
    private readonly Label _status = new() { AutoSize = true };
    private readonly Label _tailscale = new() { AutoSize = true };
    private readonly TextBox _name = new();
    private readonly TextBox _command = new() { ReadOnly = true };
    private readonly Label _code = new() { AutoSize = true };
    private readonly PictureBox _qr = new() { SizeMode = PictureBoxSizeMode.Zoom, Visible = false };
    private readonly ListBox _phones = new() { HorizontalScrollbar = true };
    private readonly ListBox _activity = new() { HorizontalScrollbar = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };
    private string _pairCode = "";
    private DateTime _expires;
    private string _listKey = "";

    public SyncForm(ServerController server, DesktopSettings settings)
    {
        (_server, _settings) = (server, settings);
        Text = "Sync";
        BackColor = Theme.Window;
        ForeColor = Theme.Text;
        StartPosition = FormStartPosition.CenterParent;
        MaximizeBox = MinimizeBox = ShowInTaskbar = false;
        ClientSize = new Size(Dp(520), Dp(600));
        _body.Padding = new Padding(Dp(14));

        _on.Checked = settings.ServerEnabled;
        _port.Value = Math.Clamp(settings.Port, 1024, 65535);
        _name.Text = settings.TailnetName;
        _name.PlaceholderText = "Tailnet name, if it is not detected";
        foreach (Control box in new Control[] { _name, _command }) box.Width = Dp(470);
        _phones.Size = new Size(Dp(470), Dp(80));
        _activity.Size = new Size(Dp(470), Dp(160));
        _qr.Size = new Size(Dp(200), Dp(200));
        foreach (Control input in new Control[] { _port, _name, _command, _phones, _activity })
        {
            input.BackColor = Theme.Column;
            input.ForeColor = Theme.Text;
        }

        Add(_on, new Label { Text = "Port", AutoSize = true }, _port,
            MakeButton("Restart server", () => Apply()), _status,
            _tailscale, _name, _command,
            MakeButton("Copy command", () => Clipboard.SetText(_command.Text)),
            MakeButton("Refresh Tailscale", async () => await DetectAsync()),
            MakeButton("Pair a phone", Pair), _code, _qr,
            new Label { Text = "Paired phones", AutoSize = true }, _phones,
            MakeButton("Revoke selected", Revoke),
            new Label { Text = "Sync activity (last 50)", AutoSize = true }, _activity);
        Controls.Add(_body);

        _on.CheckedChanged += (_, _) => Apply();
        _name.TextChanged += (_, _) => { _settings.TailnetName = _name.Text.Trim(); _settings.TrySave(); Tick(); };
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();
    }

    private int Dp(int value) => LogicalToDeviceUnits(value);

    private void Add(params Control[] controls) => _body.Controls.AddRange(controls);

    private static Button MakeButton(string text, Action click)
    {
        var button = new Button
        {
            Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat,
            BackColor = Theme.ButtonFill, ForeColor = Theme.Text
        };
        button.Click += (_, _) => click();
        return button;
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Theme.ApplyDarkTitleBar(Handle);
        await DetectAsync();
    }

    private async Task DetectAsync()
    {
        _tailscale.Text = "Checking Tailscale...";
        var state = await _server.DetectAsync();
        if (IsDisposed) return;
        _tailscale.Text = state switch
        {
            TailscaleState.Ready => $"Ready. Phone address: https://{_server.DetectedName}",
            TailscaleState.NotSignedIn => "Tailscale: not signed in",
            _ => "Tailscale not found"
        };
        _name.Visible = state != TailscaleState.Ready;
        Tick();
    }

    private void Apply()
    {
        _settings.ServerEnabled = _on.Checked;
        _settings.Port = (int)_port.Value;
        _settings.TrySave();
        if (_on.Checked) _server.Start();
        else _server.Stop();
        Tick();
    }

    private void Pair()
    {
        _pairCode = _server.Pairing.NewCode();
        _expires = DateTime.Now.AddMinutes(5);
        _qr.Image?.Dispose();
        _qr.Image = null;
        if (_server.TailnetName.Length > 0)
        {
            string link = $"taskboard://pair?host={Uri.EscapeDataString(_server.TailnetName)}"
                          + $"&code={_pairCode}&server={_settings.ServerId}";
            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(link, QRCodeGenerator.ECCLevel.M);
            // The bitmap needs its stream for as long as it lives
            _qr.Image = Image.FromStream(new MemoryStream(new PngByteQRCode(data).GetGraphic(8)));
        }
        Tick();
    }

    private void Revoke()
    {
        var devices = _server.Pairing.Devices;
        int i = _phones.SelectedIndex;
        if (i < 0 || i >= devices.Count) return;
        _server.Pairing.Revoke(devices[i].TokenHash);
        Tick();
    }

    private void Tick()
    {
        _status.Text = $"Status: {_server.Status}";
        _command.Text = $"tailscale serve --bg --https=443 http://127.0.0.1:{_settings.Port}";

        bool live = _server.Running && _pairCode.Length > 0 && _server.Pairing.HasCode;
        var left = _expires - DateTime.Now;
        _code.Text = live ? $"Code: {_pairCode}   ({left:m\\:ss} left)"
            : !_server.Running ? "Turn the server on to pair a phone" : "";
        _qr.Visible = live && _qr.Image is not null;

        // Rebuild the lists only when they change, so the selection survives
        var devices = _server.Pairing.Devices;
        var activity = _server.Log.Recent();
        string key = string.Join("|", devices.Select(d => $"{d.TokenHash}{d.LastSeen:g}"))
                     + activity.FirstOrDefault()?.Time.Ticks + activity.Count;
        if (key == _listKey) return;
        _listKey = key;
        _phones.Items.Clear();
        foreach (var d in devices) _phones.Items.Add($"{d.Name}   last seen {d.LastSeen.LocalDateTime:g}");
        _activity.Items.Clear();
        foreach (var a in activity)
            _activity.Items.Add($"{a.Time.LocalDateTime:g}  {a.Device}  {a.Kind}  {a.Title} [{a.Field}]: "
                                + a.LostValue.ReplaceLineEndings(" "));
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
            _qr.Image?.Dispose();
        }
        base.Dispose(disposing);
    }
}
