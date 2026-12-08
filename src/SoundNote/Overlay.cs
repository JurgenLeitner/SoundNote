namespace SoundNote;

/// <summary>The corner popup: timed (after a device change) or held (while the hotkey is down).</summary>
internal sealed class Overlay : IDisposable
{
    private readonly LayeredWindow _win = new(interactive: false);
    private readonly System.Windows.Forms.Timer _hold = new();
    private readonly System.Windows.Forms.Timer _fade = new() { Interval = 15 };
    private readonly Func<AppSettings> _settings;
    private int _fadeStep;
    private const int FadeSteps = 10;
    private bool _held;

    public Overlay(Func<AppSettings> settings)
    {
        _settings = settings;
        _hold.Tick += (_, _) => { _hold.Stop(); if (!_held) StartFade(); };
        _fade.Tick += (_, _) =>
        {
            _fadeStep++;
            if (_fadeStep >= FadeSteps) { _fade.Stop(); _win.Hide(); return; }
            _win.Present((byte)(255 * (FadeSteps - _fadeStep) / FadeSteps));
        };
    }

    public bool IsHeld => _held;

    /// <summary>Shows the card for the configured duration, then fades it out.</summary>
    public void ShowTimed(IReadOnlyList<CardRow> rows)
    {
        if (_held) { Update(rows); return; }
        Display(rows);
        _hold.Interval = _settings().DurationMs;
        _hold.Start();
    }

    /// <summary>Shows the card until <see cref="Release"/> is called.</summary>
    public void ShowHeld(IReadOnlyList<CardRow> rows)
    {
        _held = true;
        Display(rows);
    }

    /// <summary>Refreshes the content if the card is on screen (e.g. device changed while held).</summary>
    public void Update(IReadOnlyList<CardRow> rows)
    {
        if (_win.IsShown) Display(rows);
    }

    public void Release()
    {
        _held = false;
        _hold.Stop();
        _fade.Stop();
        _win.Hide();
    }

    private void Display(IReadOnlyList<CardRow> rows)
    {
        _fade.Stop();
        _hold.Stop();
        var s = _settings();
        var screen = Screen.PrimaryScreen ?? Screen.AllScreens[0];
        var wa = screen.WorkingArea;
        float scale = Native.ScaleForPoint(new Point(wa.Left + wa.Width / 2, wa.Top + wa.Height / 2));
        var bmp = CardRenderer.Render(rows, s.OpacityPercent, scale);
        int m = (int)(20 * scale);
        int x = s.Corner is OverlayCorner.TopLeft or OverlayCorner.BottomLeft ? wa.Left + m : wa.Right - m - bmp.Width;
        int y = s.Corner is OverlayCorner.TopLeft or OverlayCorner.TopRight ? wa.Top + m : wa.Bottom - m - bmp.Height;
        _win.SetContent(bmp, new Point(x, y));
        _win.Present(255);
    }

    private void StartFade()
    {
        _fadeStep = 0;
        _fade.Start();
    }

    public void Dispose()
    {
        _hold.Dispose();
        _fade.Dispose();
        _win.Dispose();
    }
}
