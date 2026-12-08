namespace SoundNote;

/// <summary>
/// Registers a global hotkey and reports when it is pressed and when the combination is let go.
/// </summary>
internal sealed class HoldHotkey : NativeWindow, IDisposable
{
    private static int _nextId = 0x5D01;
    private readonly int Id = _nextId++;
    private readonly System.Windows.Forms.Timer _poll = new() { Interval = 25 };
    private Keys _keys;
    private bool _registered;
    private bool _down;
    private DateTime _pressedAt;
    private static readonly TimeSpan MinVisible = TimeSpan.FromMilliseconds(300);

    public event Action? Pressed;
    public event Action? Released;

    public HoldHotkey()
    {
        CreateHandle(new CreateParams { Caption = "SoundNoteHotkey", Parent = Native.HWND_MESSAGE });
        _poll.Tick += (_, _) => CheckHeld();
    }

    /// <summary>Registers the hotkey. Returns false if another app already uses it.</summary>
    public bool Register(Keys keys)
    {
        Unregister();
        _keys = keys;
        var vk = (uint)(keys & Keys.KeyCode);
        if (vk == 0) return false;
        uint mods = Native.MOD_NOREPEAT;
        if (keys.HasFlag(Keys.Control)) mods |= Native.MOD_CONTROL;
        if (keys.HasFlag(Keys.Shift)) mods |= Native.MOD_SHIFT;
        if (keys.HasFlag(Keys.Alt)) mods |= Native.MOD_ALT;
        _registered = Native.RegisterHotKey(Handle, Id, mods, vk);
        return _registered;
    }

    public void Unregister()
    {
        if (_registered) Native.UnregisterHotKey(Handle, Id);
        _registered = false;
        if (_down) { _down = false; _poll.Stop(); Released?.Invoke(); }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt32() == Id && !_down)
        {
            _down = true;
            _pressedAt = DateTime.UtcNow;
            Pressed?.Invoke();
            _poll.Start();
        }
        base.WndProc(ref m);
    }

    private bool ComboHeld()
    {
        if (!Native.IsKeyDown((int)(_keys & Keys.KeyCode))) return false;
        if (_keys.HasFlag(Keys.Control) && !Native.IsKeyDown(Native.VK_CONTROL)) return false;
        if (_keys.HasFlag(Keys.Shift) && !Native.IsKeyDown(Native.VK_SHIFT)) return false;
        if (_keys.HasFlag(Keys.Alt) && !Native.IsKeyDown(Native.VK_MENU)) return false;
        return true;
    }

    private void CheckHeld()
    {
        if (ComboHeld() || DateTime.UtcNow - _pressedAt < MinVisible) return;
        _poll.Stop();
        _down = false;
        Released?.Invoke();
    }

    public void Dispose()
    {
        Unregister();
        _poll.Dispose();
        DestroyHandle();
    }
}
