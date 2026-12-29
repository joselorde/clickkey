// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace ClickKey;

public partial class DiagnosticsPage : Page
{
    private readonly AppController _app = AppController.Instance;
    private readonly ICollectionView _view;

    public DiagnosticsPage()
    {
        InitializeComponent();
        _view = CollectionViewSource.GetDefaultView(_app.Log);
        _view.Filter = Accept;
        Entries.ItemsSource = _view;
        Loaded += (_, _) => { _app.Log.CollectionChanged += OnNew; ScrollToEnd(); };
        Unloaded += (_, _) => _app.Log.CollectionChanged -= OnNew;
    }

    private bool Accept(object o)
    {
        if (o is not LogEntry e) return false;
        var kindOk = e.Kind switch
        {
            LogKind.Ligacao => ShowConnections.IsChecked == true,
            LogKind.Pacote => ShowPackets.IsChecked == true,
            LogKind.Botao => ShowButtons.IsChecked == true,
            LogKind.Tecla => ShowKeys.IsChecked == true,
            _ => ShowGeneral.IsChecked == true,
        };
        var text = Search.Text.Trim();
        return kindOk && (text.Length == 0 || e.ToString().Contains(text, StringComparison.OrdinalIgnoreCase));
    }

    private void OnNew(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Add) ScrollToEnd();
    }

    private void ScrollToEnd()
    {
        if (Entries.Items.Count > 0) Entries.ScrollIntoView(Entries.Items[^1]);
    }

    private void OnFilter(object sender, RoutedEventArgs e) { _view.Refresh(); ScrollToEnd(); }
    private void OnSearch(object sender, TextChangedEventArgs e) { _view?.Refresh(); }

    private void OnCopy(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetText(string.Join(Environment.NewLine, _view.Cast<LogEntry>().Select(x => x.ToString()))); }
        catch (Exception ex) { AppLog.Write("Não foi possível copiar: " + ex.Message); }
    }

    private void OnClear(object sender, RoutedEventArgs e) => _app.Log.Clear();

    private void OnFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(Settings.DirectoryPath);
            Process.Start(new ProcessStartInfo(Settings.DirectoryPath) { UseShellExecute = true });
        }
        catch (Exception ex) { AppLog.Write("Não foi possível abrir a pasta: " + ex.Message); }
    }
}
