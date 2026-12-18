using System.Diagnostics;
using System.Reflection;

namespace SoundNote;

/// <summary>
/// Version, copyright, project link and the full GPL-3.0 text (embedded in the exe).
/// These are the "Appropriate Legal Notices" the GPL asks an interactive program to show.
/// </summary>
internal sealed class AboutForm : Form
{
    private const string RepoUrl = "https://github.com/JurgenLeitner/SoundNote";

    public AboutForm()
    {
        Text = "About Sound Note";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96F, 96F);
        Font = new Font("Segoe UI", 9F);
        ClientSize = new Size(600, 560);
        MinimumSize = new Size(440, 380);
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = true;
        Padding = new Padding(14);
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath!); } catch { /* default icon */ }

        var title = new Label
        {
            Text = $"Sound Note  v{Updater.CurrentVersion.ToString(3)}",
            Font = new Font("Segoe UI Semibold", 13F),
            AutoSize = true,
            Margin = new Padding(0, 0, 0, 2),
        };

        var notice = new Label
        {
            Text = "Copyright (C) 2026 Jurgen Leitner\n\n" +
                   "This program is free software: you can redistribute it and/or modify it under the terms of the " +
                   "GNU General Public License, version 3.\n" +
                   "It comes with ABSOLUTELY NO WARRANTY, to the extent permitted by law, and the authors accept no " +
                   "liability for its use. See sections 15 and 16 of the license below.",
            AutoSize = true,
            MaximumSize = new Size(570, 0),
            Margin = new Padding(0, 0, 0, 6),
        };

        var link = new LinkLabel { Text = RepoUrl, AutoSize = true, Margin = new Padding(0, 0, 0, 10) };
        link.LinkClicked += (_, _) => Process.Start(new ProcessStartInfo(RepoUrl) { UseShellExecute = true });

        var license = new TextBox
        {
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            Dock = DockStyle.Fill,
            Font = new Font("Consolas", 9F),
            BackColor = SystemColors.Window,
            Text = ReadLicense(),
            TabStop = false,
        };

        var close = new Button { Text = "Close", AutoSize = true, Anchor = AnchorStyles.Right, Margin = new Padding(0, 10, 0, 0) };
        close.Click += (_, _) => Close();
        AcceptButton = close;
        CancelButton = close;

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(title, 0, 0);
        layout.Controls.Add(notice, 0, 1);
        layout.Controls.Add(link, 0, 2);
        layout.Controls.Add(license, 0, 3);
        layout.Controls.Add(close, 0, 4);
        Controls.Add(layout);

        Shown += (_, _) => { close.Focus(); license.SelectionLength = 0; };
    }

    private static string ReadLicense()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("LICENSE.txt");
        if (stream == null) return $"GNU General Public License v3. See {RepoUrl}/blob/main/LICENSE";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
    }
}
