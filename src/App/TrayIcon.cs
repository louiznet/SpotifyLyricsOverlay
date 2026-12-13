using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace LyricsOverlay.App;

/// <summary>The icon near the clock, with the right-click menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ContextMenuStrip _menu = new();
    private readonly WinForms.ToolStripMenuItem _show, _hide, _lock, _unlock;

    public TrayIcon(AppController app)
    {
        _show = new WinForms.ToolStripMenuItem("Show lyrics", null, (_, _) => app.Overlay.SetUserHidden(false));
        _hide = new WinForms.ToolStripMenuItem("Hide lyrics", null, (_, _) => app.Overlay.SetUserHidden(true));
        _lock = new WinForms.ToolStripMenuItem("Lock position", null, (_, _) => app.Overlay.SetLocked(true));
        _unlock = new WinForms.ToolStripMenuItem("Unlock position", null, (_, _) => app.Overlay.SetLocked(false));

        _menu.Items.Add(_show);
        _menu.Items.Add(_hide);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(_lock);
        _menu.Items.Add(_unlock);
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add(new WinForms.ToolStripMenuItem("Settings…", null, (_, _) => app.OpenSettings()));
        _menu.Items.Add(new WinForms.ToolStripMenuItem("Restart application", null, (_, _) => app.Restart()));
        _menu.Items.Add(new WinForms.ToolStripMenuItem("Exit application", null, (_, _) => app.Exit()));

        // only the relevant choice of each pair is available
        _menu.Opening += (_, _) =>
        {
            _show.Enabled = app.Overlay.IsHidden;
            _hide.Enabled = !app.Overlay.IsHidden;
            _lock.Enabled = !app.Overlay.IsLocked;
            _unlock.Enabled = app.Overlay.IsLocked;
        };

        Drawing.Icon icon;
        try { icon = Drawing.Icon.ExtractAssociatedIcon(StartupManager.ExePath) ?? Drawing.SystemIcons.Application; }
        catch { icon = Drawing.SystemIcons.Application; }

        _icon = new WinForms.NotifyIcon
        {
            Icon = icon,
            Text = "Spotify Lyrics Overlay",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => app.OpenSettings();
    }

    public void ShowBalloon(string title, string text) =>
        _icon.ShowBalloonTip(6000, title, text, WinForms.ToolTipIcon.Info);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _menu.Dispose();
    }
}
