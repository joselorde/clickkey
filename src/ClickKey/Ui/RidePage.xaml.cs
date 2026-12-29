// SPDX-License-Identifier: GPL-3.0-only
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Wpf.Ui.Controls;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClickKey;

public partial class RidePage : Page
{
    private readonly AppController _app = AppController.Instance;
    private readonly ControllerView _left, _right, _click;
    private readonly TextBlock _leftStatus, _rightStatus, _clickStatus, _leftMeta, _rightMeta, _clickMeta;
    private readonly DispatcherTimer _refresh;
    private readonly HashSet<DeviceSlot> _watched = [];
    private bool _buildingChips;

    public RidePage()
    {
        InitializeComponent();
        (_left, _leftStatus, _leftMeta) = BuildCard(LeftCard, ControllerKind.PlayLeft, "Play esquerdo");
        (_click, _clickStatus, _clickMeta) = BuildCard(ClickCard, ControllerKind.Click, "Click V1");
        (_right, _rightStatus, _rightMeta) = BuildCard(RightCard, ControllerKind.PlayRight, "Play direito");
        Editor.Closed += CloseEditor;
        Editor.Changed += RefreshMapping;
        _refresh = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _refresh.Tick += (_, _) => RefreshDevices();
        Loaded += (_, _) =>
        {
            _app.PropertyChanged += OnAppChanged;
            _app.ButtonVisual += OnButtonVisual;
            _app.ProfileChanged += OnProfileChanged;
            _app.Devices.Slots.CollectionChanged += OnSlotsChanged;
            WatchSlots();
            BuildChips();
            RefreshAll();
            _refresh.Start();
        };
        Unloaded += (_, _) =>
        {
            _app.PropertyChanged -= OnAppChanged;
            _app.ButtonVisual -= OnButtonVisual;
            _app.ProfileChanged -= OnProfileChanged;
            _app.Devices.Slots.CollectionChanged -= OnSlotsChanged;
            foreach (var s in _watched) s.PropertyChanged -= OnSlotChanged;
            _watched.Clear();
            _refresh.Stop();
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && EditorLayer.Visibility == Visibility.Visible && !Editor.Capturing) { CloseEditor(); e.Handled = true; }
        };
    }

    private (ControllerView, TextBlock, TextBlock) BuildCard(Border card, ControllerKind kind, string title)
    {
        var dock = new DockPanel();
        var header = new StackPanel();
        var name = new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold };
        name.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var status = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        status.SetResourceReference(StyleProperty, "Muted");
        status.TextWrapping = TextWrapping.NoWrap;
        AutomationProperties.SetName(status, "Estado do " + title);
        header.Children.Add(name);
        header.Children.Add(status);
        DockPanel.SetDock(header, Dock.Top);
        var meta = new TextBlock { Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        meta.SetResourceReference(StyleProperty, "Muted");
        meta.TextWrapping = TextWrapping.NoWrap;
        DockPanel.SetDock(meta, Dock.Bottom);
        var view = new ControllerView(kind) { Margin = new Thickness(0, 12, 0, 0) };
        view.ButtonClicked += OpenEditor;
        AutomationProperties.SetName(view, title + " desenhado");
        dock.Children.Add(header);
        dock.Children.Add(meta);
        dock.Children.Add(view);
        card.Child = dock;
        return (view, status, meta);
    }

    // ---------------- Estado ----------------

    private void OnAppChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(AppController.StatusTitle) or nameof(AppController.StatusDetail) or nameof(AppController.StatusTone)
                or nameof(AppController.Paused) or nameof(AppController.LastAction):
                RefreshStatus();
                break;
            case nameof(AppController.ActiveProfile) or nameof(AppController.ProfileModeText) or nameof(AppController.AutoProfile):
                RefreshProfile();
                break;
        }
    }

    private void RefreshAll()
    {
        RefreshStatus();
        RefreshProfile();
        RefreshDevices();
    }

    private void RefreshStatus()
    {
        StatusTitle.Text = _app.StatusTitle;
        StatusDetail.Text = _app.StatusDetail;
        LastAction.Text = _app.LastAction;
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, _app.StatusTone switch
        {
            StatusTone.Ready => "SystemFillColorSuccessBrush",
            StatusTone.Warning => "SystemFillColorCautionBrush",
            StatusTone.Paused => "SystemFillColorCriticalBrush",
            _ => "TextFillColorTertiaryBrush",
        });
        AutomationProperties.SetName(StatusDot, "Estado: " + _app.StatusTitle);
        PauseText.Text = _app.Paused ? "Retomar teclas" : "Pausar teclas";
        PauseIcon.Symbol = _app.Paused ? SymbolRegular.Play24 : SymbolRegular.Pause24;
        PauseButton.Appearance = _app.Paused ? ControlAppearance.Caution : ControlAppearance.Primary;
        AutomationProperties.SetName(PauseButton, PauseText.Text);
    }

    private void RefreshProfile()
    {
        ProfileMode.Text = _app.AutoProfile ? "Automático: muda com a janela do jogo" : "Manual";
        SyncChips();
        RefreshMapping();
    }

    private void RefreshMapping()
    {
        var p = _app.ActiveProfile;
        _left.SetMapping(p);
        _right.SetMapping(p);
        _click.SetMapping(p);
    }

    private void OnProfileChanged()
    {
        BuildChips();
        RefreshProfile();
        if (EditorLayer.Visibility == Visibility.Visible) Editor.Reload(_app.ActiveProfile);
    }

    private void BuildChips()
    {
        _buildingChips = true;
        Chips.Children.Clear();
        var auto = new RadioButton { Content = "Automático", GroupName = "perfil", Tag = "auto", ToolTip = "Muda de perfil conforme a janela em primeiro plano" };
        auto.SetResourceReference(StyleProperty, "Chip");
        auto.Checked += (_, _) => { if (!_buildingChips) _app.AutoProfile = true; };
        Chips.Children.Add(auto);
        foreach (var profile in _app.Settings.Profiles)
        {
            var chip = new RadioButton { Content = profile.Name, GroupName = "perfil", Tag = profile };
            chip.SetResourceReference(StyleProperty, "Chip");
            AutomationProperties.SetName(chip, "Perfil " + profile.Name);
            chip.Checked += (_, _) => { if (!_buildingChips) _app.SelectProfile(profile); };
            Chips.Children.Add(chip);
        }
        _buildingChips = false;
        SyncChips();
    }

    private void SyncChips()
    {
        _buildingChips = true;
        foreach (RadioButton chip in Chips.Children)
        {
            var isAuto = chip.Tag is "auto";
            chip.IsChecked = isAuto ? _app.AutoProfile : !_app.AutoProfile && ReferenceEquals(chip.Tag, _app.ActiveProfile);
            // No modo automático, o perfil escolhido também fica sublinhado.
            if (chip.Tag is Profile p)
            {
                chip.FontWeight = ReferenceEquals(p, _app.ActiveProfile) ? FontWeights.SemiBold : FontWeights.Normal;
                chip.ToolTip = ReferenceEquals(p, _app.ActiveProfile) ? "Perfil ativo" : "Escolher este perfil manualmente";
            }
            if (isAuto) chip.Content = _app.AutoProfile ? $"Automático · {_app.ActiveProfile.Name}" : "Automático";
        }
        _buildingChips = false;
    }

    private void OnPause(object sender, RoutedEventArgs e) => _app.TogglePause();

    // ---------------- Comandos ----------------

    private void OnSlotsChanged(object? sender, NotifyCollectionChangedEventArgs e) { WatchSlots(); RefreshDevices(); }

    private void WatchSlots()
    {
        foreach (var s in _app.Devices.Slots)
            if (_watched.Add(s)) s.PropertyChanged += OnSlotChanged;
        foreach (var gone in _watched.Where(s => !_app.Devices.Slots.Contains(s)).ToArray())
        {
            gone.PropertyChanged -= OnSlotChanged;
            _watched.Remove(gone);
        }
    }

    private void OnSlotChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DeviceSlot.LeftPaddle) or nameof(DeviceSlot.RightPaddle)) RefreshPaddles();
        else RefreshDevices();
    }

    private IEnumerable<DeviceSlot> SlotsFor(ControllerKind kind) => _app.Devices.Slots.Where(s => kind switch
    {
        ControllerKind.PlayLeft => s.Kind is DeviceKind.PlayLeft or DeviceKind.PlayFw2,
        ControllerKind.PlayRight => s.Kind is DeviceKind.PlayRight or DeviceKind.PlayFw2,
        _ => s.Kind == DeviceKind.ClickV1,
    });

    private void RefreshDevices()
    {
        Describe(ControllerKind.PlayLeft, _leftStatus, _leftMeta);
        Describe(ControllerKind.PlayRight, _rightStatus, _rightMeta);
        Describe(ControllerKind.Click, _clickStatus, _clickMeta);
        RefreshPaddles();
    }

    private void Describe(ControllerKind kind, TextBlock status, TextBlock meta)
    {
        var slots = SlotsFor(kind).ToList();
        if (slots.Count == 0)
        {
            status.Text = kind == ControllerKind.Click ? "Não configurado · página Comandos" : "Ainda não encontrado · página Comandos";
            meta.Text = kind == ControllerKind.Click ? "Bateria — · Sinal —" : "Bateria — · Sinal — · Patilha —";
            return;
        }
        var s = slots.FirstOrDefault(x => x.IsConnected) ?? slots.FirstOrDefault(x => x.IsActive) ?? slots[0];
        status.Text = s.State switch
        {
            LinkState.Connected => "Ligado" + (s.Kind == DeviceKind.PlayFw2 ? " · firmware 2.x" : ""),
            LinkState.Connecting => "A ligar…",
            LinkState.Searching => "A procurar…",
            LinkState.Waiting => "À espera do comando…",
            LinkState.Blocked => "Livre para o Zwift",
            _ => s.IsPlay ? "Desligado (liga-se quando o MyWhoosh abrir)" : "Desligado",
        };
        status.ToolTip = s.Status;
        meta.Text = $"Bateria {s.BatteryText} · Sinal {s.SignalText}";
    }

    private void RefreshPaddles()
    {
        int Strongest(IEnumerable<int> values) => values.OrderByDescending(Math.Abs).FirstOrDefault();
        var left = Strongest(SlotsFor(ControllerKind.PlayLeft).Where(s => s.IsConnected).Select(s => s.LeftPaddle));
        var right = Strongest(SlotsFor(ControllerKind.PlayRight).Where(s => s.IsConnected).Select(s => s.RightPaddle));
        _left.SetPaddle(left);
        _right.SetPaddle(right);
        var leftSlot = SlotsFor(ControllerKind.PlayLeft).FirstOrDefault(s => s.IsConnected);
        var rightSlot = SlotsFor(ControllerKind.PlayRight).FirstOrDefault(s => s.IsConnected);
        if (leftSlot is not null) _leftMeta.Text = $"Bateria {leftSlot.BatteryText} · Sinal {leftSlot.SignalText} · Patilha {PaddleText(false, left)}";
        if (rightSlot is not null) _rightMeta.Text = $"Bateria {rightSlot.BatteryText} · Sinal {rightSlot.SignalText} · Patilha {PaddleText(true, right)}";
    }

    private static string PaddleText(bool right, int value) => value == 0 ? "em repouso"
        : $"{(PlayProtocol.PaddleButton(right, value) is ButtonId.L_PaddleIn or ButtonId.R_PaddleIn ? "para dentro" : "para fora")} ({value:+#;-#;0})";

    private void OnButtonVisual(ButtonId id, bool down)
    {
        foreach (var view in new[] { _left, _right, _click })
            if (view.Contains(id)) view.SetLit(id, down);
    }

    // ---------------- Editor ----------------

    private void OpenEditor(ButtonId id)
    {
        Editor.Open(id, _app.ActiveProfile);
        EditorLayer.Visibility = Visibility.Visible;
        foreach (var v in new[] { _left, _right, _click }) v.SetSelected(id);
        Editor.FocusFirst();
    }

    private void CloseEditor()
    {
        EditorLayer.Visibility = Visibility.Collapsed;
        foreach (var v in new[] { _left, _right, _click }) v.SetSelected(null);
        var target = new[] { _left, _right, _click }.SelectMany(v => v.Buttons).FirstOrDefault(b => b.Id == Editor.Button);
        target?.Focus();
    }

    private void OnOverlayClick(object sender, MouseButtonEventArgs e) => CloseEditor();

    /// <summary>Para a pré-visualização: abre o editor num botão.</summary>
    internal void PreviewEditor(ButtonId id) => OpenEditor(id);
    internal void PreviewLit(ButtonId id) => OnButtonVisual(id, true);
    internal void PreviewClose() => CloseEditor();
}
