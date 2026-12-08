namespace SoundNote;

internal sealed class SettingsForm : Form
{
    private readonly NumericUpDown _duration = new() { Minimum = 0.2m, Maximum = 30m, DecimalPlaces = 1, Increment = 0.1m, Width = 80 };
    private readonly TrackBar _opacity = new() { Minimum = 20, Maximum = 100, TickFrequency = 10, SmallChange = 5, LargeChange = 10, Width = 200, AutoSize = false, Height = 32 };
    private readonly Label _opacityLabel = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly ComboBox _corner = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
    private readonly CheckBox _onOutput = new() { Text = "Show popup when the sound output device changes", AutoSize = true };
    private readonly CheckBox _onInput = new() { Text = "Show popup when the microphone changes", AutoSize = true };
    private readonly CheckBox _hotkeyOn = new() { Text = "Enable hotkey (popup stays while the keys are held)", AutoSize = true };
    private readonly HotkeyBox _hotkey = new() { Width = 220 };
    private readonly CheckBox _switchOn = new() { Text = "Enable switch hotkey (moves to the next sound output device)", AutoSize = true };
    private readonly HotkeyBox _switchKey = new() { Width = 220 };
    private readonly CheckBox _micOn = new() { Text = "Enable mic switch hotkey (moves to the next microphone)", AutoSize = true };
    private readonly HotkeyBox _micKey = new() { Width = 220 };
    private readonly CheckBox _autostart = new() { Text = "Start Sound Note with Windows", AutoSize = true };

    private readonly Action<AppSettings> _preview;
    public AppSettings Result { get; private set; }

    public SettingsForm(AppSettings current, Action<AppSettings> preview)
    {
        _preview = preview;
        Result = current.Clone();

        Text = "Sound Note settings";
        Icon = TrayIcons.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Font = new Font("Segoe UI", 9f);
        Padding = new Padding(14);
        ShowInTaskbar = true;
        TopMost = true;

        _corner.Items.AddRange(new object[] { "Top right", "Top left", "Bottom right", "Bottom left" });

        var grid = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        void Row(string label, Control c)
        {
            grid.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 8, 12, 3) });
            c.Margin = new Padding(3, 5, 3, 3);
            grid.Controls.Add(c);
        }
        void Full(Control c, int top = 4)
        {
            c.Margin = new Padding(3, top, 3, 3);
            grid.Controls.Add(c);
            grid.SetColumnSpan(c, 2);
        }
        Control Header(string t) => new Label { Text = t, AutoSize = true, Font = new Font("Segoe UI Semibold", 10f) };

        Full(Header("Popup"), 0);
        var durPanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        durPanel.Controls.Add(_duration);
        durPanel.Controls.Add(new Label { Text = "seconds", AutoSize = true, Margin = new Padding(4, 6, 0, 0) });
        Row("Show for", durPanel);
        var opPanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        opPanel.Controls.Add(_opacity);
        _opacityLabel.Margin = new Padding(4, 6, 0, 0);
        opPanel.Controls.Add(_opacityLabel);
        Row("Background opacity", opPanel);
        Row("Position", _corner);
        Full(_onOutput, 8);
        Full(_onInput);

        Full(Header("Show devices hotkey"), 14);
        Full(_hotkeyOn);
        var hkPanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        hkPanel.Controls.Add(_hotkey);
        var reset = new Button { Text = "Default", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
        reset.Click += (_, _) => _hotkey.Value = new AppSettings().Hotkey;
        hkPanel.Controls.Add(reset);
        Row("Key combination", hkPanel);
        Full(Header("Switch device hotkeys"), 14);
        Full(_switchOn);
        var swPanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        swPanel.Controls.Add(_switchKey);
        var resetSw = new Button { Text = "Default", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
        resetSw.Click += (_, _) => _switchKey.Value = new AppSettings().SwitchHotkey;
        swPanel.Controls.Add(resetSw);
        Row("Key combination", swPanel);
        Full(_micOn, 8);
        var micPanel = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        micPanel.Controls.Add(_micKey);
        var resetMic = new Button { Text = "Default", AutoSize = true, Margin = new Padding(6, 0, 0, 0) };
        resetMic.Click += (_, _) => _micKey.Value = new AppSettings().MicSwitchHotkey;
        micPanel.Controls.Add(resetMic);
        Row("Key combination", micPanel);
        Full(new Label { Text = "While SteelSeries Sonar runs, the switch hotkeys skip devices excluded in Sonar.", AutoSize = true, ForeColor = SystemColors.GrayText });
        Full(new Label { Text = "Click a box and press the new combination (Ctrl, Shift and/or Alt + a key).", AutoSize = true, ForeColor = SystemColors.GrayText });

        Full(Header("General"), 14);
        Full(_autostart);

        var buttons = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, Margin = new Padding(0, 16, 0, 0) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        var save = new Button { Text = "Save", AutoSize = true };
        var previewBtn = new Button { Text = "Preview", AutoSize = true };
        save.Click += (_, _) =>
        {
            var r = Collect();
            var used = new List<Keys>();
            if (r.HotkeyEnabled) used.Add(r.Hotkey);
            if (r.SwitchHotkeyEnabled) used.Add(r.SwitchHotkey);
            if (r.MicSwitchHotkeyEnabled) used.Add(r.MicSwitchHotkey);
            if (used.Distinct().Count() != used.Count)
            {
                MessageBox.Show(this, "Each hotkey must be different.", "Sound Note", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            Result = r; DialogResult = DialogResult.OK; Close();
        };
        previewBtn.Click += (_, _) => _preview(Collect());
        buttons.Controls.Add(cancel);
        buttons.Controls.Add(save);
        buttons.Controls.Add(previewBtn);
        grid.Controls.Add(buttons);
        grid.SetColumnSpan(buttons, 2);

        Controls.Add(grid);
        AcceptButton = save;
        CancelButton = cancel;

        _duration.Value = Math.Clamp(current.DurationMs / 1000m, _duration.Minimum, _duration.Maximum);
        _opacity.Value = current.OpacityPercent;
        _corner.SelectedIndex = (int)current.Corner;
        _onOutput.Checked = current.ShowOnOutputChange;
        _onInput.Checked = current.ShowOnInputChange;
        _hotkeyOn.Checked = current.HotkeyEnabled;
        _hotkey.Value = current.Hotkey;
        _switchOn.Checked = current.SwitchHotkeyEnabled;
        _switchKey.Value = current.SwitchHotkey;
        _micOn.Checked = current.MicSwitchHotkeyEnabled;
        _micKey.Value = current.MicSwitchHotkey;
        _autostart.Checked = current.StartWithWindows;

        _opacity.ValueChanged += (_, _) => _opacityLabel.Text = $"{_opacity.Value} %";
        _opacityLabel.Text = $"{_opacity.Value} %";
        _hotkeyOn.CheckedChanged += (_, _) => _hotkey.Enabled = _hotkeyOn.Checked;
        _hotkey.Enabled = _hotkeyOn.Checked;
        _switchOn.CheckedChanged += (_, _) => _switchKey.Enabled = _switchOn.Checked;
        _switchKey.Enabled = _switchOn.Checked;
        _micOn.CheckedChanged += (_, _) => _micKey.Enabled = _micOn.Checked;
        _micKey.Enabled = _micOn.Checked;
    }

    private AppSettings Collect()
    {
        var s = Result.Clone();
        s.DurationMs = (int)(_duration.Value * 1000);
        s.OpacityPercent = _opacity.Value;
        s.Corner = (OverlayCorner)Math.Max(0, _corner.SelectedIndex);
        s.ShowOnOutputChange = _onOutput.Checked;
        s.ShowOnInputChange = _onInput.Checked;
        s.HotkeyEnabled = _hotkeyOn.Checked;
        s.Hotkey = _hotkey.Value;
        s.SwitchHotkeyEnabled = _switchOn.Checked;
        s.SwitchHotkey = _switchKey.Value;
        s.MicSwitchHotkeyEnabled = _micOn.Checked;
        s.MicSwitchHotkey = _micKey.Value;
        s.StartWithWindows = _autostart.Checked;
        return s;
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Activate();
        TopMost = false;
    }
}

/// <summary>Text box that records a key combination instead of text.</summary>
internal sealed class HotkeyBox : TextBox
{
    private Keys _value;

    public HotkeyBox()
    {
        ShortcutsEnabled = false;
        ReadOnly = true;
        BackColor = SystemColors.Window;
        Cursor = Cursors.Hand;
    }

    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public Keys Value
    {
        get => _value;
        set { _value = value; Text = AppSettings.HotkeyText(value); }
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        var code = keyData & Keys.KeyCode;
        var mods = keyData & Keys.Modifiers;
        if (mods == Keys.None && code is Keys.Tab or Keys.Escape or Keys.Enter)
            return base.ProcessCmdKey(ref msg, keyData);

        if (code is Keys.ControlKey or Keys.ShiftKey or Keys.Menu or Keys.LWin or Keys.RWin)
        {
            Text = AppSettings.HotkeyText(mods) + " + …";
            return true;
        }
        if (mods == Keys.None || mods == Keys.Shift)
        {
            // Needs Ctrl and/or Alt, otherwise it would block normal typing.
            Text = "Use Ctrl and/or Alt + a key";
            return true;
        }
        Value = code | mods;
        return true;
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if ((e.KeyData & Keys.Modifiers) == Keys.None && !Text.Equals(AppSettings.HotkeyText(_value)))
            Text = AppSettings.HotkeyText(_value);
    }

    protected override void OnLeave(EventArgs e)
    {
        base.OnLeave(e);
        Text = AppSettings.HotkeyText(_value);
    }
}
