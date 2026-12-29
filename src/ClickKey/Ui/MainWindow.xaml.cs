// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Windows;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Controls;

namespace ClickKey;

public partial class MainWindow : FluentWindow
{
    private readonly AppController _app = AppController.Instance;
    private bool _exitReady;
    private bool _closing;
    internal Tray? Tray { get; set; }

    public MainWindow()
    {
        InitializeComponent();
        Nav.SetPageProviderService(new PageProvider());
        Loaded += (_, _) => Nav.Navigate(typeof(RidePage));
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized && _app.Settings.MinimizeToTray && Tray is not null) Tray.HideWindow();
        };
    }

    internal void NavigateTo(Type page) => Nav.Navigate(page);

    protected override async void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_exitReady) return;
        e.Cancel = true;
        if (_closing) return;
        _closing = true;
        IsEnabled = false;
        Tray?.Dispose();
        try { await _app.ShutdownAsync(); }
        catch (Exception ex) { AppLog.Write("Ao sair: " + ex.Message); }
        _exitReady = true;
        // Nunca fechar dentro do próprio OnClosing (o encerramento pode terminar de forma síncrona).
        _ = Dispatcher.BeginInvoke(Close);
    }

    /// <summary>Uma instância de cada página, para manter o estado ao navegar.</summary>
    private sealed class PageProvider : INavigationViewPageProvider
    {
        private readonly Dictionary<Type, object> _pages = [];
        public object? GetPage(Type pageType)
        {
            if (!_pages.TryGetValue(pageType, out var page)) _pages[pageType] = page = Activator.CreateInstance(pageType)!;
            return page;
        }
    }
}
