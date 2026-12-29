// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;

namespace ClickKey;

public partial class ButtonEditor : UserControl
{
    private readonly AppController _app = AppController.Instance;
    private Profile _profile = null!;
    private bool _loading;
    private sealed record PresetItem(string Label, MyWhooshAction? Action) { public override string ToString() => Label; }
    private sealed record KeyItem(string Label, ushort? Vk) { public override string ToString() => Label; }

    internal ButtonId Button { get; private set; }
    internal bool Capturing => Capture.Capturing || DoubleCapture.Capturing || LongCapture.Capturing;
    internal event Action? Closed;
    internal event Action? Changed;

    public ButtonEditor()
    {
        InitializeComponent();
        PresetBox.ItemsSource = new[] { new PresetItem("— escolher uma ação MyWhoosh —", null) }
            .Concat(MyWhooshActions.All.Select(a => new PresetItem(a.Name, a))).ToArray();
        KeyBox.ItemsSource = new[] { new KeyItem("— escolher uma tecla —", null) }
            .Concat(KeyChoice.All.Select(k => new KeyItem(k.Label, k.VirtualKey))).ToArray();
        Capture.Captured += stroke =>
        {
            if (stroke is null) { Update(m => { m.Type = ActionType.None; m.Key = null; m.Preset = null; }); return; }
            Update(m => { if (m.Type == ActionType.None) m.Type = ActionType.Tap; m.Key = stroke; m.Preset = null; });
        };
        DoubleCapture.Captured += stroke => Update(m => m.DoubleTap = stroke);
        LongCapture.Captured += stroke => Update(m => m.LongPress = stroke);
    }

    internal void Open(ButtonId id, Profile profile)
    {
        Button = id;
        Reload(profile);
        TestBox.Text = "";
        TestResult.Text = "";
    }

    internal void Reload(Profile profile)
    {
        _profile = profile;
        TitleText.Text = ButtonInfo.Title(Button);
        ProfileText.Text = $"Perfil «{profile.Name}»";
        Show(profile.Get(Button));
    }

    internal void FocusFirst() => (_profile.Get(Button).Type switch
    {
        ActionType.Hold => TypeHold,
        ActionType.None => TypeNone,
        _ => TypeTap,
    }).Focus();

    private void Show(ButtonMapping m)
    {
        _loading = true;
        TypeTap.IsChecked = m.Type == ActionType.Tap;
        TypeHold.IsChecked = m.Type == ActionType.Hold;
        TypeNone.IsChecked = m.Type == ActionType.None;
        Capture.Stroke = m.Key;
        ModCtrl.IsChecked = m.Key?.Ctrl == true;
        ModShift.IsChecked = m.Key?.Shift == true;
        ModAlt.IsChecked = m.Key?.Alt == true;
        var presets = (PresetItem[])PresetBox.ItemsSource;
        PresetBox.SelectedItem = presets.FirstOrDefault(p => p.Action is not null && p.Action.Id == m.Preset && p.Action.Key == m.Key && p.Action.Type == m.Type) ?? presets[0];
        var keys = (KeyItem[])KeyBox.ItemsSource;
        KeyBox.SelectedItem = keys.FirstOrDefault(k => k.Vk == m.Key?.Vk) ?? keys[0];
        DoubleEnabled.IsChecked = m.DoubleTap is not null;
        DoubleCapture.Stroke = m.DoubleTap;
        LongEnabled.IsChecked = m.LongPress is not null;
        LongCapture.Stroke = m.LongPress;
        var active = m.Type != ActionType.None;
        KeySection.IsEnabled = true;
        KeySection.Opacity = active ? 1 : 0.75;
        ExtrasSection.Visibility = m.Type == ActionType.Tap ? Visibility.Visible : Visibility.Collapsed;
        HoldNote.Visibility = m.Type == ActionType.Hold ? Visibility.Visible : Visibility.Collapsed;
        DoubleCapture.IsEnabled = m.DoubleTap is not null;
        LongCapture.IsEnabled = m.LongPress is not null;
        TestButton.IsEnabled = m.IsActive;
        SavedText.Text = $"{m.Describe()} · guardado automaticamente no perfil «{_profile.Name}».";
        _loading = false;
    }

    /// <summary>Guarda automaticamente, como a v02: cada alteração aplica-se de imediato.</summary>
    private void Update(Action<ButtonMapping> change)
    {
        if (_loading) return;
        var m = _profile.Get(Button).Clone();
        change(m);
        if (m.Type != ActionType.Tap) { m.DoubleTap = null; m.LongPress = null; }
        _profile.Set(Button, m);
        _app.ProfileEdited(_profile);
        Show(m);
        Changed?.Invoke();
    }

    private void OnTypeChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        var type = TypeHold.IsChecked == true ? ActionType.Hold : TypeNone.IsChecked == true ? ActionType.None : ActionType.Tap;
        Update(m => { m.Type = type; if (type == ActionType.None) m.Preset = null; });
    }

    private void OnModifiers(object sender, RoutedEventArgs e) => Update(m =>
    {
        var key = m.Key ?? new KeyStroke(0x41);
        m.Key = key with { Ctrl = ModCtrl.IsChecked == true, Shift = ModShift.IsChecked == true, Alt = ModAlt.IsChecked == true };
        m.Preset = null;
        if (m.Type == ActionType.None) m.Type = ActionType.Tap;
    });

    private void OnPreset(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || PresetBox.SelectedItem is not PresetItem { Action: { } a }) return;
        Update(m => { m.Type = a.Type; m.Key = a.Key; m.Preset = a.Id; });
    }

    private void OnKeyList(object sender, SelectionChangedEventArgs e)
    {
        if (_loading || KeyBox.SelectedItem is not KeyItem { Vk: { } vk }) return;
        Update(m =>
        {
            m.Key = new KeyStroke(vk, ModCtrl.IsChecked == true, ModShift.IsChecked == true, ModAlt.IsChecked == true);
            m.Preset = null;
            if (m.Type == ActionType.None) m.Type = ActionType.Tap;
        });
    }

    private void OnExtras(object sender, RoutedEventArgs e) => Update(m =>
    {
        m.DoubleTap = DoubleEnabled.IsChecked == true ? m.DoubleTap ?? new KeyStroke(0x42) : null;
        m.LongPress = LongEnabled.IsChecked == true ? m.LongPress ?? new KeyStroke(0x43) : null;
    });

    private async void OnTest(object sender, RoutedEventArgs e)
    {
        var m = _profile.Get(Button);
        if (!m.IsActive) return;
        TestBox.Focus();
        TestBox.CaretIndex = TestBox.Text.Length;
        await Task.Delay(80);
        var window = Window.GetWindow(this);
        if (window is null) return;
        var hwnd = new WindowInteropHelper(window).Handle;
        var result = await _app.TestKeyAsync(m.Key!, hwnd);
        TestResult.Text = result.StartsWith("Tecla enviada") ? $"{m.Key} enviada para a caixa de teste." : result;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Closed?.Invoke();
}
