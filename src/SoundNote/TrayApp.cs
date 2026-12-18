using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace SoundNote;

internal static class TrayIcons
{
    private static Icon? _app;
    public static Icon AppIcon => _app ??= LoadAppIcon();

    private static Icon LoadAppIcon()
    {
        try
        {
            var ico = Icon.ExtractAssociatedIcon(Environment.ProcessPath!);
            if (ico != null) return ico;
        }
        catch { }
        return Draw(32);
    }

    /// <summary>Blue rounded square with a white speaker glyph, drawn at the exact tray size.</summary>
    public static Icon Draw(int size)
    {
        using var bmp = new Bitmap(size, size);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);
            float r = size * 0.22f, d = r * 2;
            using var p = new GraphicsPath();
            var rc = new RectangleF(0, 0, size - 1, size - 1);
            p.AddArc(rc.X, rc.Y, d, d, 180, 90);
            p.AddArc(rc.Right - d, rc.Y, d, d, 270, 90);
            p.AddArc(rc.Right - d, rc.Bottom - d, d, d, 0, 90);
            p.AddArc(rc.X, rc.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            using (var b = new SolidBrush(CardRenderer.Accent)) g.FillPath(b, p);
            using var f = new Font(Glyphs.FontName, size * 0.62f, GraphicsUnit.Pixel);
            var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(Glyphs.Speaker.ToString(), f, Brushes.White, new RectangleF(0, size * 0.03f, size, size), sf);
        }
        IntPtr h = bmp.GetHicon();
        var tmp = Icon.FromHandle(h);
        var icon = (Icon)tmp.Clone();
        DestroyIcon(h);
        return icon;
    }

    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr h);
}

internal sealed class TrayApp : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly ContextMenuStrip _menu = new();
    private readonly AudioMonitor _audio;
    private readonly Overlay _overlay;
    private readonly HoldHotkey _hotkey = new();
    private readonly HoldHotkey _switchHotkey = new();
    private readonly HoldHotkey _micHotkey = new();
    private DateTime _switchRequestedAt = DateTime.MinValue;
    private DateTime _micSwitchRequestedAt = DateTime.MinValue;
    private AppSettings _settings;
    private SettingsForm? _settingsForm;
    private readonly Icon _trayIcon;

    public TrayApp(bool firstRun)
    {
        _settings = AppSettings.Load();
        if (firstRun) _settings.Save();
        Autostart.Apply(_settings.StartWithWindows);

        _audio = new AudioMonitor();
        _overlay = new Overlay(() => _settings);

        _audio.OutputChanged += async d =>
        {
            UpdateTooltip();
            await RefreshSonar(announce: false); // so the popup includes the Sonar routing for the new device
            // A switch made with Sound Note's own hotkey always shows the result.
            bool fromHotkey = (DateTime.UtcNow - _switchRequestedAt).TotalSeconds < 3;
            if (_settings.ShowOnOutputChange || fromHotkey) ShowChange(OutputRows());
        };
        _audio.InputChanged += async d =>
        {
            UpdateTooltip();
            await RefreshSonar(announce: false);
            bool fromHotkey = (DateTime.UtcNow - _micSwitchRequestedAt).TotalSeconds < 3;
            if (_settings.ShowOnInputChange || fromHotkey) ShowChange(InputRows());
        };

        _sonarPoll.Tick += async (_, _) => await RefreshSonar(announce: true);
        _sonarPoll.Start();
        _ = RefreshSonar(announce: false);
        _audio.DevicesChanged += () =>
        {
            UpdateTooltip();
            if (_overlay.IsHeld) _overlay.Update(BothRows());
        };

        _hotkey.Pressed += () => _overlay.ShowHeld(BothRows());
        _hotkey.Released += () => _overlay.Release();
        _switchHotkey.Pressed += SwitchToNextOutput;
        _micHotkey.Pressed += SwitchToNextMic;

        int traySize = SystemInformation.SmallIconSize.Width;
        _trayIcon = TrayIcons.Draw(Math.Max(16, traySize));
        _tray = new NotifyIcon
        {
            Icon = _trayIcon,
            Visible = true,
            ContextMenuStrip = _menu,
        };
        // Left click opens the same menu as right click (NotifyIcon only does that for right click by itself).
        _tray.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                typeof(NotifyIcon).GetMethod("ShowContextMenu",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(_tray, null);
        };
        _menu.Opening += (_, _) => BuildMenu();
        UpdateTooltip();
        ApplyHotkey(showError: true);

        if (firstRun)
        {
            _tray.ShowBalloonTip(5000, "Sound Note is running",
                $"Hover over the tray icon to see your devices, click it for the menu. Hold {AppSettings.HotkeyText(_settings.Hotkey)} to show them on screen.",
                ToolTipIcon.Info);
        }
    }

    // ---- SteelSeries Sonar -------------------------------------------------------------
    private readonly SonarClient _sonar = new();
    private readonly SonarExclusions _sonarExclusions = new();
    private readonly System.Windows.Forms.Timer _sonarPoll = new() { Interval = 1000 };
    private bool _sonarBusy;
    private SonarRoute? _sonarOut, _sonarIn;

    private sealed record SonarRoute(string WindowsId, string Channel, AudioDevice Device);

    /// <summary>
    /// Re-reads Sonar's routing. With announce, a routing change made inside Sonar
    /// (same Windows device, different physical device) shows the popup.
    /// </summary>
    private async Task RefreshSonar(bool announce)
    {
        if (_sonarBusy)
        {
            if (announce) return; // a poll is already running
            for (int i = 0; i < 60 && _sonarBusy; i++) await Task.Delay(50);
            if (_sonarBusy) return;
        }
        _sonarBusy = true;
        try
        {
            var outDev = _audio.CurrentOutput;
            var inDev = _audio.CurrentInput;
            SonarState? state = null;
            if (SonarClient.IsSonarDevice(outDev) || SonarClient.IsSonarDevice(inDev))
                state = await _sonar.GetStateAsync();

            var newOut = Resolve(state, outDev, isInput: false);
            var newIn = Resolve(state, inDev, isInput: true);

            bool outMoved = Moved(_sonarOut, newOut);
            bool inMoved = Moved(_sonarIn, newIn);
            bool anyChange = _sonarOut != newOut || _sonarIn != newIn;
            _sonarOut = newOut;
            _sonarIn = newIn;

            if (anyChange)
            {
                UpdateTooltip();
                if (_overlay.IsHeld) _overlay.Update(BothRows());
                else if (announce)
                {
                    var rows = new List<CardRow>();
                    if (outMoved && _settings.ShowOnOutputChange) rows.AddRange(OutputRows());
                    if (inMoved && _settings.ShowOnInputChange) rows.AddRange(InputRows());
                    if (rows.Count > 0) _overlay.ShowTimed(rows);
                }
            }
        }
        catch { /* Sonar info is optional */ }
        finally { _sonarBusy = false; }
    }

    // Only a change of the physical device behind the same Windows device counts as a Sonar change;
    // Windows device changes are announced by the normal handlers.
    private static bool Moved(SonarRoute? before, SonarRoute? now) =>
        before != null && now != null && before.WindowsId == now.WindowsId && before.Device.Id != now.Device.Id;

    private SonarRoute? Resolve(SonarState? state, AudioDevice? win, bool isInput)
    {
        if (state == null || win == null || !SonarClient.IsSonarDevice(win)) return null;
        if (state.Route(win, isInput) is not { } r) return null;
        var dev = _audio.GetById(r.deviceId);
        return dev == null ? null : new SonarRoute(win.Id, r.label, dev);
    }

    private List<CardRow> OutputRows()
    {
        var rows = new List<CardRow> { Glyphs.Output(_audio.CurrentOutput) };
        if (_sonarOut != null) rows.Add(Glyphs.Sonar(false, _sonarOut.Channel, _sonarOut.Device));
        return rows;
    }

    private List<CardRow> InputRows()
    {
        var rows = new List<CardRow> { Glyphs.Input(_audio.CurrentInput) };
        if (_sonarIn != null) rows.Add(Glyphs.Sonar(true, _sonarIn.Channel, _sonarIn.Device));
        return rows;
    }

    /// <summary>Windows output, Windows mic, then (when Sonar is in use) Sonar output and Sonar mic.</summary>
    private List<CardRow> BothRows()
    {
        var rows = new List<CardRow> { Glyphs.Output(_audio.CurrentOutput), Glyphs.Input(_audio.CurrentInput) };
        if (_sonarOut != null) rows.Add(Glyphs.Sonar(false, _sonarOut.Channel, _sonarOut.Device));
        if (_sonarIn != null) rows.Add(Glyphs.Sonar(true, _sonarIn.Channel, _sonarIn.Device));
        return rows;
    }

    private void ShowChange(List<CardRow> rows)
    {
        if (_overlay.IsHeld) { _overlay.Update(BothRows()); return; }
        _overlay.ShowTimed(rows);
    }

    private void ApplyHotkey(bool showError)
    {
        _hotkey.Unregister();
        _switchHotkey.Unregister();
        _micHotkey.Unregister();
        var failed = new List<string>();
        if (_settings.HotkeyEnabled && !_hotkey.Register(_settings.Hotkey))
            failed.Add(AppSettings.HotkeyText(_settings.Hotkey));
        if (_settings.SwitchHotkeyEnabled && _settings.SwitchHotkey != _settings.Hotkey
            && !_switchHotkey.Register(_settings.SwitchHotkey))
            failed.Add(AppSettings.HotkeyText(_settings.SwitchHotkey));
        if (_settings.MicSwitchHotkeyEnabled && _settings.MicSwitchHotkey != _settings.Hotkey
            && _settings.MicSwitchHotkey != _settings.SwitchHotkey
            && !_micHotkey.Register(_settings.MicSwitchHotkey))
            failed.Add(AppSettings.HotkeyText(_settings.MicSwitchHotkey));
        if (failed.Count > 0 && showError)
        {
            _tray.ShowBalloonTip(6000, "Hotkey unavailable",
                $"{string.Join(" and ", failed)} {(failed.Count > 1 ? "are" : "is")} already used by another app. Pick a different one in Sound Note settings.",
                ToolTipIcon.Warning);
        }
    }

    private async void SwitchToNextOutput() => await SwitchNext(isInput: false);
    private async void SwitchToNextMic() => await SwitchNext(isInput: true);

    /// <summary>
    /// Switches to the next sound output or microphone (alphabetical, wrapping around).
    /// When Windows is using a SteelSeries Sonar device and Sonar is running, the Sonar channel is
    /// moved to the next physical device instead, so audio keeps going through Sonar.
    /// While Sonar runs, devices excluded in Sonar's own device lists are skipped.
    /// </summary>
    private async Task SwitchNext(bool isInput)
    {
        if (isInput) _micSwitchRequestedAt = DateTime.UtcNow; else _switchRequestedAt = DateTime.UtcNow;
        var flow = isInput ? EDataFlow.Capture : EDataFlow.Render;
        var current = isInput ? _audio.CurrentInput : _audio.CurrentOutput;
        List<CardRow> Rows() => isInput ? InputRows() : OutputRows();

        SonarState? state = null;
        try { state = await _sonar.GetStateAsync(); } catch { }
        bool Excluded(AudioDevice d, string[] lists) =>
            state != null && _sonarExclusions.IsExcluded(d.Id, _audio.GetHardwareId(d.Id), lists);

        if (state != null && SonarClient.IsSonarDevice(current) && state.Route(current!, isInput) is { } route)
        {
            var lists = SonarExclusions.ListsForRoute(route.key);
            var physical = _audio.ListActive(flow)
                .Where(d => !SonarClient.IsSonarDevice(d) && (d.Id == route.deviceId || !Excluded(d, lists)))
                .ToList();
            if (physical.Count > 0)
            {
                int idx = physical.FindIndex(d => d.Id == route.deviceId);
                var target = physical[(idx + 1) % physical.Count];
                if (target.Id != route.deviceId) await _sonar.SetRouteAsync(state, route.key, target.Id);
                await RefreshSonar(announce: false);
                ShowChange(Rows());
                return;
            }
        }

        var exclusionLists = isInput ? new[] { SonarExclusions.Mic } : SonarExclusions.OutputLists;
        var devices = _audio.ListActive(flow)
            // Sonar's "Microphone" playback device only exists to feed the Sonar mic: never switch output to it.
            .Where(d => isInput || !(SonarClient.IsSonarDevice(d) && d.Name.Contains("Microphone", StringComparison.OrdinalIgnoreCase)))
            .Where(d => d.Id == current?.Id || SonarClient.IsSonarDevice(d) || !Excluded(d, exclusionLists))
            .ToList();
        int i = devices.FindIndex(d => d.Id == current?.Id);
        var next = devices.Count == 0 ? null : devices[(i + 1) % devices.Count];
        if (next == null || next.Id == current?.Id) { ShowChange(Rows()); return; }
        _audio.SetDefault(next.Id); // the change event then shows the popup
    }

    private void UpdateTooltip()
    {
        // Windows limits tray tooltips to 127 characters, so names are kept compact.
        static string Short(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";
        static string Compact(AudioDevice? d) => d == null ? "none"
            : SonarClient.IsSonarDevice(d) ? d.Name.Replace("SteelSeries Sonar - ", "Sonar ", StringComparison.OrdinalIgnoreCase)
                                                   .Replace(" (SteelSeries Sonar Virtual Audio Device)", "", StringComparison.OrdinalIgnoreCase)
            : d.Name;

        string text = "";
        for (int width = 60; width >= 16; width -= 4)
        {
            var lines = new List<string> { "Out: " + Short(Compact(_audio.CurrentOutput), width) };
            if (_sonarOut != null) lines.Add("   → " + Short(_sonarOut.Device.Name, width));
            lines.Add("Mic: " + Short(Compact(_audio.CurrentInput), width));
            if (_sonarIn != null) lines.Add("   → " + Short(_sonarIn.Device.Name, width));
            text = string.Join("\n", lines);
            if (text.Length <= 127) break;
        }
        _tray.Text = text.Length > 127 ? text[..127] : text;
    }

    private void BuildMenu()
    {
        _menu.Items.Clear();

        _menu.Items.Add(DeviceMenu("Sound output", EDataFlow.Render, _audio.CurrentOutput));
        _menu.Items.Add(DeviceMenu("Microphone", EDataFlow.Capture, _audio.CurrentInput));
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Settings…", null, (_, _) => OpenSettings());
        _menu.Items.Add(_checkingUpdates ? "Checking for updates…" : "Check for updates…", null, async (_, _) => await CheckForUpdates())
            .Enabled = !_checkingUpdates;
        _menu.Items.Add("Windows sound settings", null, (_, _) => OpenUri("ms-settings:sound"));
        _menu.Items.Add("About && license…", null, (_, _) => ShowAbout());
        _menu.Items.Add(new ToolStripSeparator());
        _menu.Items.Add("Exit", null, (_, _) => ExitThread());
    }

    private ToolStripMenuItem DeviceMenu(string title, EDataFlow flow, AudioDevice? current)
    {
        var root = new ToolStripMenuItem(title);
        var devices = _audio.ListActive(flow);
        if (devices.Count == 0)
            root.DropDownItems.Add(new ToolStripMenuItem("No devices") { Enabled = false });
        foreach (var d in devices)
        {
            var item = new ToolStripMenuItem(d.Name) { Checked = d.Id == current?.Id };
            var id = d.Id;
            item.Click += (_, _) => _audio.SetDefault(id);
            root.DropDownItems.Add(item);
        }
        return root;
    }

    private AboutForm? _about;

    private void ShowAbout()
    {
        if (_about is { IsDisposed: false }) { _about.Activate(); return; }
        _about = new AboutForm();
        _about.FormClosed += (_, _) => _about = null;
        _about.Show();
        _about.Activate();
    }

    public void OpenSettings()
    {
        if (_settingsForm != null) { _settingsForm.Activate(); return; }
        _hotkey.Unregister(); // so the combinations can be typed into the settings window
        _switchHotkey.Unregister();
        _micHotkey.Unregister();
        using var form = _settingsForm = new SettingsForm(_settings, preview =>
        {
            // Show with the unsaved values (duration and opacity are read at display time).
            var saved = _settings;
            _settings = preview;
            try { _overlay.ShowTimed(BothRows()); }
            finally { _settings = saved; }
        });
        try
        {
            if (form.ShowDialog() == DialogResult.OK)
            {
                _settings = form.Result;
                _settings.Save();
                Autostart.Apply(_settings.StartWithWindows);
            }
        }
        finally
        {
            _settingsForm = null;
            ApplyHotkey(showError: true);
        }
    }

    // ---- Manual update check (only when the user clicks it) -----------------------------
    private bool _checkingUpdates;

    private async Task CheckForUpdates()
    {
        if (_checkingUpdates) return;
        _checkingUpdates = true;
        const string title = "Sound Note updates";
        try
        {
            Updater.ReleaseInfo latest;
            try { latest = await Updater.GetLatestAsync(); }
            catch (Exception ex)
            {
                if (Ask($"Couldn't check for updates.\n\n{ex.Message}\n\nOpen the releases page in your browser instead?",
                        title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    Updater.OpenUrl(Updater.ReleasesPage);
                return;
            }

            var current = Updater.CurrentVersion;
            if (latest.Version <= current)
            {
                Ask($"You have the latest version ({current}).", title, MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (Ask($"Version {latest.Version} is available (you have {current}).\n\nDownload the installer ({latest.AssetName}) to your Downloads folder?",
                    title, MessageBoxButtons.YesNo, MessageBoxIcon.Information) != DialogResult.Yes)
                return;

            _tray.ShowBalloonTip(3000, "Sound Note", $"Downloading version {latest.Version}…", ToolTipIcon.Info);
            string file;
            try { file = await Updater.DownloadAsync(latest); }
            catch (Exception ex)
            {
                if (Ask($"The download failed.\n\n{ex.Message}\n\nOpen the release page to download it in your browser?",
                        title, MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    Updater.OpenUrl(latest.PageUrl);
                return;
            }

            var (ok, reason) = Updater.VerifySignature(file);
            if (!ok)
            {
                try { File.Delete(file); } catch { }
                Ask($"The downloaded file was deleted because its signature check failed.\n\n{reason}",
                    title, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var answer = Ask($"Version {latest.Version} is downloaded and verified.\n{reason}\n\nSaved to:\n{file}\n\n" +
                             "Install it now? Sound Note will close during the update and your settings are kept.\n" +
                             "Choose No to install it later yourself.",
                             title, MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            if (answer == DialogResult.Yes) Updater.RunInstaller(file);
            else Updater.ShowInFolder(file);
        }
        catch (Exception ex)
        {
            Ask($"Something went wrong: {ex.Message}", title, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        finally { _checkingUpdates = false; }
    }

    private static DialogResult Ask(string text, string caption, MessageBoxButtons buttons, MessageBoxIcon icon)
    {
        // A hidden top-most owner keeps the dialog in front, since a tray app has no window of its own.
        using var owner = new Form { TopMost = true, ShowInTaskbar = false, Opacity = 0, StartPosition = FormStartPosition.CenterScreen, Size = new Size(1, 1) };
        owner.Show();
        owner.Activate();
        return MessageBox.Show(owner, text, caption, buttons, icon);
    }

    private static void OpenUri(string uri)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true }); }
        catch { }
    }

    protected override void ExitThreadCore()
    {
        _tray.Visible = false;
        _tray.Dispose();
        _hotkey.Dispose();
        _switchHotkey.Dispose();
        _micHotkey.Dispose();
        _overlay.Dispose();
        _sonarPoll.Dispose();
        _sonar.Dispose();
        _audio.Dispose();
        _menu.Dispose();
        _trayIcon.Dispose();
        base.ExitThreadCore();
    }
}
