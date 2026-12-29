// SPDX-License-Identifier: GPL-3.0-only
// Ícone junto ao relógio, com menu Abrir / Pausar / Libertar Play / Sair.
using System.ComponentModel;
using System.Windows;
using WinForms = System.Windows.Forms;

namespace ClickKey;

internal sealed class Tray : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly WinForms.ToolStripMenuItem _pause, _play;
    private readonly MainWindow _window;
    private readonly AppController _app;
    private bool _balloonShown;

    public Tray(MainWindow window, AppController app)
    {
        _window = window;
        _app = app;
        var menu = new WinForms.ContextMenuStrip();
        menu.Items.Add("Abrir ClickKey", null, (_, _) => ShowWindow());
        _pause = new WinForms.ToolStripMenuItem("Pausar teclas", null, (_, _) => _app.TogglePause());
        _play = new WinForms.ToolStripMenuItem("Libertar Play", null, async (_, _) => await _app.TogglePlayAsync());
        menu.Items.Add(_pause);
        menu.Items.Add(_play);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Sair", null, (_, _) => { ShowWindow(); _window.Close(); });
        menu.Opening += (_, _) => Refresh();
        using var stream = typeof(Tray).Assembly.GetManifestResourceStream("ClickKey.Assets.ClickKey.ico");
        _icon = new WinForms.NotifyIcon
        {
            Icon = stream is null ? System.Drawing.SystemIcons.Application : new System.Drawing.Icon(stream, 32, 32),
            Text = "ClickKey",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.DoubleClick += (_, _) => ShowWindow();
        _app.PropertyChanged += OnAppChanged;
        Refresh();
    }

    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppController.StatusTitle) or nameof(AppController.Paused) or nameof(AppController.PlayButtonText)) Refresh();
    }

    private void Refresh()
    {
        _pause.Text = _app.Paused ? "Retomar teclas" : "Pausar teclas";
        _play.Text = _app.PlayButtonText;
        _play.Enabled = _app.Devices.PlayActive || !_app.ZwiftRunning;
        var text = "ClickKey · " + _app.StatusTitle;
        _icon.Text = text.Length > 63 ? text[..63] : text;
    }

    public void HideWindow()
    {
        _window.Hide();
        if (_balloonShown) return;
        _balloonShown = true;
        _icon.ShowBalloonTip(3000, "ClickKey continua ativo", "Para voltar à janela, faz duplo clique no ícone junto ao relógio.", WinForms.ToolTipIcon.Info);
    }

    public void ShowWindow()
    {
        _window.Show();
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Activate();
    }

    public void Dispose()
    {
        _app.PropertyChanged -= OnAppChanged;
        _icon.Visible = false;
        _icon.Dispose();
    }
}
