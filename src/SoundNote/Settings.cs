using System.Text.Json;
using Microsoft.Win32;

namespace SoundNote;

internal enum OverlayCorner { TopRight, TopLeft, BottomRight, BottomLeft }

internal sealed class AppSettings
{
    /// <summary>How long the popup stays on screen after a device change, in milliseconds.</summary>
    public int DurationMs { get; set; } = 1000;
    /// <summary>Background opacity of the popup, 20-100 %.</summary>
    public int OpacityPercent { get; set; } = 80;
    public OverlayCorner Corner { get; set; } = OverlayCorner.TopRight;
    public bool ShowOnOutputChange { get; set; } = true;
    public bool ShowOnInputChange { get; set; } = true;
    public bool StartWithWindows { get; set; } = true;
    /// <summary>Hotkey as Keys flags (key code + Control/Shift/Alt). Default Ctrl+Shift+Alt+D.</summary>
    public Keys Hotkey { get; set; } = Keys.Control | Keys.Shift | Keys.Alt | Keys.D;
    public bool HotkeyEnabled { get; set; } = true;
    /// <summary>Hotkey that switches to the next sound output device. Default Ctrl+Shift+Alt+S.</summary>
    public Keys SwitchHotkey { get; set; } = Keys.Control | Keys.Shift | Keys.Alt | Keys.S;
    public bool SwitchHotkeyEnabled { get; set; } = true;
    /// <summary>Hotkey that switches to the next microphone. Default Ctrl+Shift+Alt+M.</summary>
    public Keys MicSwitchHotkey { get; set; } = Keys.Control | Keys.Shift | Keys.Alt | Keys.M;
    public bool MicSwitchHotkeyEnabled { get; set; } = true;

    private static string Dir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SoundNote");
    private static string FilePath => Path.Combine(Dir, "settings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static bool Exists => File.Exists(FilePath);

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Json);
                if (s != null) { s.Clamp(); return s; }
            }
        }
        catch { /* fall back to defaults */ }
        return new AppSettings();
    }

    public void Save()
    {
        Clamp();
        Directory.CreateDirectory(Dir);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }

    private void Clamp()
    {
        DurationMs = Math.Clamp(DurationMs, 200, 30000);
        OpacityPercent = Math.Clamp(OpacityPercent, 20, 100);
    }

    public AppSettings Clone() => (AppSettings)MemberwiseClone();

    public static string HotkeyText(Keys k)
    {
        var parts = new List<string>();
        if (k.HasFlag(Keys.Control)) parts.Add("Ctrl");
        if (k.HasFlag(Keys.Shift)) parts.Add("Shift");
        if (k.HasFlag(Keys.Alt)) parts.Add("Alt");
        var code = k & Keys.KeyCode;
        if (code != Keys.None) parts.Add(KeyName(code));
        return string.Join(" + ", parts);
    }

    private static string KeyName(Keys code) => code switch
    {
        >= Keys.D0 and <= Keys.D9 => ((char)('0' + (code - Keys.D0))).ToString(),
        Keys.Oemtilde => "`",
        Keys.OemMinus => "-",
        Keys.Oemplus => "=",
        Keys.Oemcomma => ",",
        Keys.OemPeriod => ".",
        Keys.OemQuestion => "/",
        Keys.OemSemicolon => ";",
        Keys.OemQuotes => "'",
        Keys.OemOpenBrackets => "[",
        Keys.OemCloseBrackets => "]",
        Keys.OemPipe => "\\",
        _ => code.ToString(),
    };
}

internal static class Autostart
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "SoundNote";

    public static void Apply(bool enabled)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true)
                            ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (enabled)
                key.SetValue(ValueName, $"\"{Environment.ProcessPath}\" --startup");
            else if (key.GetValue(ValueName) != null)
                key.DeleteValue(ValueName, false);
        }
        catch { /* not critical */ }
    }
}
