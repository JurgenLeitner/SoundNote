using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;

namespace SoundNote;

internal sealed record CardRow(char Glyph, string Caption, string Text, Color? Accent = null);

internal static class Glyphs
{
    public const char Speaker = '';
    public const char Microphone = '';
    public const char Headphone = '';
    public static readonly Color SonarAccent = Color.FromArgb(255, 82, 0);

    private static string? _font;
    public static string FontName => _font ??= Detect();

    private static string Detect()
    {
        using var fonts = new InstalledFontCollection();
        foreach (var f in fonts.Families)
            if (f.Name == "Segoe Fluent Icons") return f.Name;
        return "Segoe MDL2 Assets";
    }

    public static CardRow Output(AudioDevice? d) => Row(Speaker, "Sound output", d, "No output device");
    public static CardRow Input(AudioDevice? d) => Row(Microphone, "Microphone", d, "No microphone");

    /// <summary>Row showing the physical device a SteelSeries Sonar channel plays to.</summary>
    public static CardRow Sonar(bool input, string channel, AudioDevice d) =>
        Row(input ? Microphone : Headphone, input ? "Sonar mic uses" : $"Sonar {channel} plays on", d, "") with { Accent = SonarAccent };

    /// <summary>
    /// Windows names look like "Speakers (Realtek Audio)": the part before the brackets
    /// goes in large text, the hardware name in brackets goes in the small caption.
    /// </summary>
    private static CardRow Row(char glyph, string caption, AudioDevice? d, string none)
    {
        if (d == null) return new(glyph, caption, none);
        var name = d.Name.Trim();
        int open = name.LastIndexOf(" (", StringComparison.Ordinal);
        if (open > 0 && name.EndsWith(')'))
        {
            var main = name[..open].Trim();
            var hw = name[(open + 2)..^1].Trim();
            if (main.Length > 0 && hw.Length > 0) return new(glyph, $"{caption}  ·  {hw}", main);
        }
        return new(glyph, caption, name);
    }
}

/// <summary>Draws the rounded, semi-transparent card used by the overlay and the tray popup.</summary>
internal static class CardRenderer
{
    public static readonly Color Accent = Color.FromArgb(0, 120, 212);

    public static Bitmap Render(IReadOnlyList<CardRow> rows, int opacityPercent, float scale)
    {
        float S(float v) => v * scale;

        using var nameFont = new Font("Segoe UI Semibold", S(15), FontStyle.Regular, GraphicsUnit.Pixel);
        using var capFont = new Font("Segoe UI", S(11.5f), FontStyle.Regular, GraphicsUnit.Pixel);
        using var glyphFont = new Font(Glyphs.FontName, S(17), FontStyle.Regular, GraphicsUnit.Pixel);

        float pad = S(14), icon = S(38), gap = S(12), rowH = S(42), rowGap = S(10);
        float maxText = S(520);

        float textW = S(140);
        using (var probe = new Bitmap(1, 1))
        using (var g = Graphics.FromImage(probe))
        {
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            foreach (var r in rows)
            {
                textW = Math.Max(textW, g.MeasureString(r.Text, nameFont).Width);
                textW = Math.Max(textW, g.MeasureString(r.Caption, capFont).Width);
            }
        }
        textW = Math.Min(textW + S(4), maxText);

        int w = (int)Math.Ceiling(pad + icon + gap + textW + pad + S(4));
        int h = (int)Math.Ceiling(pad * 2 + rows.Count * rowH + (rows.Count - 1) * rowGap);

        var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.Clear(Color.Transparent);

            int bgAlpha = (int)Math.Round(255 * opacityPercent / 100.0);
            float radius = S(12);
            using (var path = RoundRect(new RectangleF(0.5f, 0.5f, w - 1, h - 1), radius))
            {
                using var bg = new SolidBrush(Color.FromArgb(bgAlpha, 28, 28, 30));
                g.FillPath(bg, path);
                using var border = new Pen(Color.FromArgb(Math.Min(255, bgAlpha / 3 + 20), 255, 255, 255), Math.Max(1, S(1)));
                g.DrawPath(border, path);
            }

            var fmt = new StringFormat(StringFormatFlags.NoWrap) { Trimming = StringTrimming.EllipsisCharacter, LineAlignment = StringAlignment.Center };
            var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };

            float y = pad;
            foreach (var r in rows)
            {
                var iconRect = new RectangleF(pad, y + (rowH - icon) / 2, icon, icon);
                using (var ib = new SolidBrush(r.Accent ?? Accent)) g.FillEllipse(ib, iconRect);
                g.DrawString(r.Glyph.ToString(), glyphFont, Brushes.White, iconRect, center);

                float tx = pad + icon + gap;
                var capRect = new RectangleF(tx, y + S(1), textW, rowH * 0.42f);
                var nameRect = new RectangleF(tx, y + rowH * 0.38f, textW, rowH * 0.62f);
                using (var cb = new SolidBrush(Color.FromArgb(185, 255, 255, 255))) g.DrawString(r.Caption, capFont, cb, capRect, fmt);
                g.DrawString(r.Text, nameFont, Brushes.White, nameRect, fmt);
                y += rowH + rowGap;
            }
        }
        return bmp;
    }

    private static GraphicsPath RoundRect(RectangleF r, float rad)
    {
        float d = rad * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}

/// <summary>
/// A borderless, per-pixel-alpha top-most window that shows a pre-rendered card.
/// </summary>
internal sealed class LayeredWindow : NativeWindow, IDisposable
{
    private readonly bool _interactive;
    private Bitmap? _bitmap;
    private Point _location;

    /// <summary>Raised when an interactive window loses focus or is clicked.</summary>
    public event Action? Dismissed;
    public bool IsShown { get; private set; }
    public Size CurrentSize => _bitmap?.Size ?? Size.Empty;

    public LayeredWindow(bool interactive)
    {
        _interactive = interactive;
        var cp = new CreateParams
        {
            Caption = "Sound Note",
            Style = Native.WS_POPUP,
            ExStyle = Native.WS_EX_LAYERED | Native.WS_EX_TOOLWINDOW | Native.WS_EX_TOPMOST
                      | (interactive ? 0 : Native.WS_EX_TRANSPARENT | Native.WS_EX_NOACTIVATE),
        };
        CreateHandle(cp);
    }

    public void SetContent(Bitmap bmp, Point location)
    {
        _bitmap?.Dispose();
        _bitmap = bmp;
        _location = location;
    }

    public void Present(byte alpha)
    {
        if (_bitmap == null) return;
        IntPtr screenDc = Native.GetDC(IntPtr.Zero);
        IntPtr memDc = Native.CreateCompatibleDC(screenDc);
        IntPtr hBmp = _bitmap.GetHbitmap(Color.FromArgb(0));
        IntPtr old = Native.SelectObject(memDc, hBmp);
        try
        {
            var size = new Native.SIZE(_bitmap.Width, _bitmap.Height);
            var src = new Native.POINT(0, 0);
            var dst = new Native.POINT(_location.X, _location.Y);
            var blend = new Native.BLENDFUNCTION
            {
                BlendOp = Native.AC_SRC_OVER,
                SourceConstantAlpha = alpha,
                AlphaFormat = Native.AC_SRC_ALPHA,
            };
            Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref blend, Native.ULW_ALPHA);
        }
        finally
        {
            Native.SelectObject(memDc, old);
            Native.DeleteObject(hBmp);
            Native.DeleteDC(memDc);
            Native.ReleaseDC(IntPtr.Zero, screenDc);
        }

        if (!IsShown)
        {
            Native.ShowWindow(Handle, _interactive ? Native.SW_SHOW : Native.SW_SHOWNOACTIVATE);
            IsShown = true;
            if (_interactive) Native.SetForegroundWindow(Handle);
        }
        Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
            Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
    }

    public void Hide()
    {
        if (!IsShown) return;
        Native.ShowWindow(Handle, Native.SW_HIDE);
        IsShown = false;
    }

    protected override void WndProc(ref Message m)
    {
        if (_interactive && IsShown)
        {
            if ((m.Msg == Native.WM_ACTIVATE && (m.WParam.ToInt64() & 0xFFFF) == 0)
                || m.Msg == Native.WM_LBUTTONUP || m.Msg == Native.WM_RBUTTONUP
                || m.Msg == Native.WM_KEYDOWN)
            {
                Dismissed?.Invoke();
            }
        }
        base.WndProc(ref m);
    }

    public void Dispose()
    {
        _bitmap?.Dispose();
        DestroyHandle();
    }
}
