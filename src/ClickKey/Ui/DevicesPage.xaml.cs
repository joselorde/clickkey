// SPDX-License-Identifier: GPL-3.0-only
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClickKey;

public partial class DevicesPage : Page
{
    private readonly AppController _app = AppController.Instance;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private CancellationTokenSource? _scanCts;

    public DevicesPage()
    {
        InitializeComponent();
        _refresh.Tick += (_, _) => Rebuild();
        Loaded += (_, _) =>
        {
            AutoPlay.IsChecked = _app.Settings.AutoConnectPlay;
            AutoReconnect.IsChecked = _app.Settings.AutoReconnect;
            _app.PropertyChanged += OnAppChanged;
            Rebuild();
            _refresh.Start();
        };
        Unloaded += (_, _) => { _app.PropertyChanged -= OnAppChanged; _refresh.Stop(); };
    }

    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AppController.PlayButtonText) or nameof(AppController.ZwiftRunning)) RefreshPlayButton();
    }

    private void RefreshPlayButton()
    {
        PlayButtonText.Text = _app.PlayButtonText;
        PlayIcon.Symbol = _app.Devices.PlayActive ? SymbolRegular.PlugDisconnected24 : SymbolRegular.PlugConnected24;
        AutomationProperties.SetName(PlayButton, _app.PlayButtonText);
        PlayButton.IsEnabled = _app.Devices.PlayActive || !_app.ZwiftRunning;
        PlayRule.Text = _app.ZwiftRunning ? "O Zwift está aberto: os Play não são ligados." : _app.Supervisor.Reason;
    }

    private async void OnScan(object sender, RoutedEventArgs e)
    {
        if (_scanCts is not null || _app.Preview) return;
        _scanCts = new CancellationTokenSource();
        ScanButton.IsEnabled = false;
        ScanRing.Visibility = Visibility.Visible;
        ScanStatus.Text = "A procurar durante 8 segundos… carrega num botão de cada comando.";
        try
        {
            var found = await _app.Devices.ScanAsync(_scanCts.Token);
            ShowFound(found);
            ScanStatus.Text = found.Count == 0
                ? "Nenhum comando encontrado. Acorda-os, verifica as pilhas e o Bluetooth, e volta a procurar."
                : $"{found.Count} comando(s) encontrado(s).";
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ScanStatus.Text = ex.Message; AppLog.Write(LogKind.Ligacao, ex.Message); }
        finally
        {
            _scanCts.Dispose();
            _scanCts = null;
            ScanButton.IsEnabled = true;
            ScanRing.Visibility = Visibility.Collapsed;
            Rebuild();
        }
    }

    private void ShowFound(List<ClickDevice> found)
    {
        FoundList.Items.Clear();
        var fresh = found.Where(d => _app.Devices.Slots.All(s => s.Saved.Address != d.Address)).ToList();
        FoundPanel.Visibility = fresh.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var d in fresh)
        {
            var row = Row(Icon(d.Kind), d.Name, $"{ButtonInfo.KindName(d.Kind)} · {d.Address:X12} · {d.Rssi} dBm");
            var add = new Wpf.Ui.Controls.Button { Content = ButtonInfo.IsPlay(d.Kind) ? "Lembrar" : "Lembrar e ligar", Appearance = ControlAppearance.Primary, Margin = new Thickness(8, 0, 0, 0) };
            AutomationProperties.SetName(add, "Lembrar " + d.Name);
            add.Click += (_, _) =>
            {
                var slot = _app.Devices.Remember(d);
                // Os Play só se ligam quando o MyWhoosh abre (ou com «Ligar Play agora»).
                if (!slot.IsPlay) _app.Devices.Start(slot);
                _app.RequestSave();
                ShowFound(found);
                Rebuild();
            };
            row.Actions.Children.Add(add);
            FoundList.Items.Add(row.Root);
        }
    }

    private void Rebuild()
    {
        RefreshPlayButton();
        var slots = _app.Devices.Slots.ToList();
        EmptyText.Visibility = slots.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        // Reconstrói só quando a lista mudou; caso contrário atualiza os textos.
        if (SlotList.Items.Count != slots.Count || SlotList.Items.Cast<FrameworkElement>().Select(f => f.Tag).Except(slots).Any())
        {
            SlotList.Items.Clear();
            foreach (var s in slots) SlotList.Items.Add(BuildSlot(s));
        }
        foreach (FrameworkElement item in SlotList.Items) ((Action)item.DataContext)();
    }

    private FrameworkElement BuildSlot(DeviceSlot slot)
    {
        var row = Row(Icon(slot.Kind), slot.Name, "");
        var connect = new Wpf.Ui.Controls.Button { Margin = new Thickness(8, 0, 0, 0), MinWidth = 110 };
        var forget = new Wpf.Ui.Controls.Button { Content = "Esquecer", Appearance = ControlAppearance.Secondary, Margin = new Thickness(8, 0, 0, 0) };
        forget.Icon = new SymbolIcon { Symbol = SymbolRegular.Delete24 };
        AutomationProperties.SetName(forget, "Esquecer " + slot.Name);
        connect.Click += async (_, _) =>
        {
            // Os Play são geridos em conjunto: desligar um liberta os dois (senão o automático voltaria a ligá-lo).
            if (slot.IsActive && slot.IsPlay) await _app.ReleasePlayAsync();
            else if (slot.IsActive) await _app.Devices.StopAsync(slot, "Desligado pelo utilizador.");
            else if (slot.IsPlay) await _app.ConnectPlayAsync();
            else _app.Devices.Start(slot);
            Rebuild();
        };
        forget.Click += async (_, _) => { await _app.Devices.ForgetAsync(slot); _app.RequestSave(); Rebuild(); };
        row.Actions.Children.Add(connect);
        row.Actions.Children.Add(forget);
        row.Root.Tag = slot;
        row.Root.DataContext = (Action)(() =>
        {
            row.Detail.Text = $"{slot.KindName} · {slot.AddressText} · {StateText(slot)}";
            row.Extra.Text = $"Bateria {slot.BatteryText} · Sinal {slot.SignalText} · Firmware {slot.FirmwareText}" +
                (string.IsNullOrEmpty(slot.Status) || slot.Status == "Ligado" || slot.Status == "Desligado" ? "" : " · " + slot.Status);
            connect.Content = slot.IsActive ? "Desligar" : "Ligar";
            connect.Appearance = slot.IsActive ? ControlAppearance.Secondary : ControlAppearance.Primary;
            connect.IsEnabled = slot.IsActive || !slot.IsPlay || !_app.ZwiftRunning;
            AutomationProperties.SetName(connect, (slot.IsActive ? "Desligar " : "Ligar ") + slot.Name);
        });
        return row.Root;
    }

    private static string StateText(DeviceSlot s) => s.State switch
    {
        LinkState.Connected => "ligado",
        LinkState.Connecting => "a ligar…",
        LinkState.Searching => "a procurar…",
        LinkState.Waiting => "à espera do comando",
        LinkState.Blocked => "livre para o Zwift",
        _ => "desligado",
    };

    private static SymbolRegular Icon(DeviceKind kind) => kind == DeviceKind.ClickV1 ? SymbolRegular.Keyboard24 : SymbolRegular.Games24;

    private sealed record RowParts(Border Root, TextBlock Detail, TextBlock Extra, StackPanel Actions);

    private RowParts Row(SymbolRegular icon, string title, string detail)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var symbol = new SymbolIcon { Symbol = icon, FontSize = 26, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        symbol.SetResourceReference(ForegroundProperty, "ClickKeyOrangeBrush");
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var name = new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var d = new TextBlock { Text = detail, Margin = new Thickness(0, 2, 0, 0) };
        d.SetResourceReference(StyleProperty, "Muted");
        var extra = new TextBlock { Margin = new Thickness(0, 2, 0, 0) };
        extra.SetResourceReference(StyleProperty, "Muted");
        extra.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        text.Children.Add(name);
        text.Children.Add(d);
        text.Children.Add(extra);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        Grid.SetColumn(text, 1);
        Grid.SetColumn(actions, 2);
        grid.Children.Add(symbol);
        grid.Children.Add(text);
        grid.Children.Add(actions);
        var border = new Border { Child = grid, Margin = new Thickness(0, 0, 0, 10), Padding = new Thickness(18, 14, 18, 14) };
        border.SetResourceReference(StyleProperty, "Panel");
        border.Padding = new Thickness(18, 14, 18, 14);
        return new RowParts(border, d, extra, actions);
    }

    private void OnAutoPlay(object sender, RoutedEventArgs e) => _app.SetAutoConnectPlay(AutoPlay.IsChecked == true);

    private void OnAutoReconnect(object sender, RoutedEventArgs e)
    {
        _app.Settings.AutoReconnect = AutoReconnect.IsChecked == true;
        _app.RequestSave();
    }

    private async void OnPlayButton(object sender, RoutedEventArgs e)
    {
        PlayButton.IsEnabled = false;
        try { await _app.TogglePlayAsync(); }
        finally { RefreshPlayButton(); Rebuild(); }
    }
}
