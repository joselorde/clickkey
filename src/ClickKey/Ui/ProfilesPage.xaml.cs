// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClickKey;

public partial class ProfilesPage : Page
{
    private readonly AppController _app = AppController.Instance;
    private Profile? _selected;
    private bool _loading;

    public ProfilesPage()
    {
        InitializeComponent();
        Loaded += (_, _) => { _app.ProfileChanged += OnProfiles; Fill(_selected ?? _app.ActiveProfile); };
        Unloaded += (_, _) => _app.ProfileChanged -= OnProfiles;
    }

    private void OnProfiles() => Fill(_selected);

    private static bool BuiltIn(Profile p) => p.Id is ProfileDefaults.ZwiftId or ProfileDefaults.MyWhooshId;

    private void Fill(Profile? select)
    {
        _loading = true;
        List.Items.Clear();
        foreach (var p in _app.Settings.Profiles)
        {
            var title = new TextBlock { Text = p.Name, FontSize = 15, FontWeight = FontWeights.SemiBold };


            var sub = new TextBlock
            {
                Text = (ReferenceEquals(p, _app.ActiveProfile) ? "Ativo · " : "") + (p.Auto ? "automático · " : "") + string.Join(", ", p.Targets),
                FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis,
            };
            sub.Opacity = 0.8;
            var panel = new StackPanel { Margin = new Thickness(6, 6, 6, 6) };
            panel.Children.Add(title);
            panel.Children.Add(sub);
            var item = new ListBoxItem { Content = panel, Tag = p };
            System.Windows.Automation.AutomationProperties.SetName(item, "Perfil " + p.Name);
            List.Items.Add(item);
        }
        _loading = false;
        var target = List.Items.Cast<ListBoxItem>().FirstOrDefault(i => ReferenceEquals(i.Tag, select)) ?? List.Items.Cast<ListBoxItem>().FirstOrDefault();
        List.SelectedItem = target;
        ShowSelected();
    }

    private void OnSelect(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        ShowSelected();
    }

    private void ShowSelected()
    {
        _selected = (List.SelectedItem as ListBoxItem)?.Tag as Profile;
        Details.IsEnabled = _selected is not null;
        if (_selected is null) return;
        _loading = true;
        NameBox.Text = _selected.Name;
        TargetsBox.Text = string.Join(", ", _selected.Targets);
        AutoSwitch.IsChecked = _selected.Auto;
        DeleteButton.Visibility = BuiltIn(_selected) ? Visibility.Collapsed : Visibility.Visible;
        UseButton.IsEnabled = !ReferenceEquals(_selected, _app.ActiveProfile) || _app.AutoProfile;
        Message.Text = "";
        _loading = false;
        Mappings.Items.Clear();
        foreach (var id in Enum.GetValues<ButtonId>())
        {
            var grid = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(240) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var b = new TextBlock { Text = ButtonInfo.Title(id), TextTrimming = TextTrimming.CharacterEllipsis };
            b.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorSecondaryBrush");
            var a = new TextBlock { Text = _selected.Get(id).Describe(), TextWrapping = TextWrapping.Wrap };
            a.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
            Grid.SetColumn(a, 1);
            grid.Children.Add(b);
            grid.Children.Add(a);
            Mappings.Items.Add(grid);
        }
    }

    private void Changed(string message)
    {
        _app.ProfileEdited(_selected!);
        Message.Text = message;
    }

    private void OnRename(object sender, RoutedEventArgs e)
    {
        if (_loading || _selected is null) return;
        var name = NameBox.Text.Trim();
        if (name.Length == 0 || name == _selected.Name) { NameBox.Text = _selected.Name; return; }
        _selected.Name = name;
        Changed("Nome guardado.");
        Fill(_selected);
    }

    private void OnNameKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) OnRename(sender, e); }
    private void OnTargetsKey(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) OnTargets(sender, e); }

    private void OnTargets(object sender, RoutedEventArgs e)
    {
        if (_loading || _selected is null) return;
        var targets = TargetsBox.Text.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(t => t.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? t[..^4] : t).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (targets.SequenceEqual(_selected.Targets)) return;
        _selected.Targets = targets;
        Changed("Destinos guardados.");
        Fill(_selected);
    }

    private void OnAuto(object sender, RoutedEventArgs e)
    {
        if (_loading || _selected is null) return;
        _selected.Auto = AutoSwitch.IsChecked == true;
        Changed(_selected.Auto ? "Este perfil passa a ser escolhido automaticamente." : "Este perfil só é usado quando o escolheres.");
        Fill(_selected);
    }

    private void OnUse(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        _app.SelectProfile(_selected);
        Fill(_selected);
    }

    private void OnDuplicate(object sender, RoutedEventArgs e)
    {
        var source = _selected ?? _app.ActiveProfile;
        var name = source.Name + " (cópia)";
        for (var i = 2; _app.Settings.Profiles.Any(p => p.Name == name); i++) name = $"{source.Name} (cópia {i})";
        var copy = source.Clone(name);
        _app.Settings.Profiles.Add(copy);
        _app.ProfilesChanged();
        Fill(copy);
        Message.Text = "Cópia criada. Ativa «Escolher automaticamente» para a usar em vez do original.";
    }

    private async void OnReset(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = "Repor predefinições",
            Content = $"Repor os botões do perfil «{_selected.Name}»" + (_selected.Base is "Zwift" or "MyWhoosh" ? $" para as predefinições {_selected.Base}" : "") + "?",
            PrimaryButtonText = "Repor",
            CloseButtonText = "Cancelar",
        };
        if (await box.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
        ProfileDefaults.ResetToDefaults(_selected, _app.Settings.PlusKey, _app.Settings.MinusKey);
        _app.Settings.Normalize();
        Changed("Predefinições repostas.");
        Fill(_selected);
    }

    private void OnExport(object sender, RoutedEventArgs e)
    {
        if (_selected is null) return;
        var dialog = new SaveFileDialog { Filter = "Perfil ClickKey (*.json)|*.json", FileName = $"ClickKey-{_selected.Name}.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try { File.WriteAllText(dialog.FileName, ProfileDefaults.Export(_selected)); Message.Text = "Exportado para " + dialog.FileName; }
        catch (Exception ex) { Message.Text = "Não foi possível exportar: " + ex.Message; }
    }

    private void OnImport(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = "Perfil ClickKey (*.json)|*.json" };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var profile = ProfileDefaults.Import(File.ReadAllText(dialog.FileName));
            _app.Settings.Profiles.Add(profile);
            _app.Settings.Normalize();
            _app.ProfilesChanged();
            Fill(profile);
            Message.Text = "Perfil importado.";
        }
        catch (Exception ex) { Message.Text = "Ficheiro inválido: " + ex.Message; }
    }

    private async void OnDelete(object sender, RoutedEventArgs e)
    {
        if (_selected is null || BuiltIn(_selected)) return;
        var box = new Wpf.Ui.Controls.MessageBox
        {
            Title = "Eliminar perfil", Content = $"Eliminar o perfil «{_selected.Name}»?", PrimaryButtonText = "Eliminar", CloseButtonText = "Cancelar",
        };
        if (await box.ShowDialogAsync() != Wpf.Ui.Controls.MessageBoxResult.Primary) return;
        _app.Settings.Profiles.Remove(_selected);
        _selected = null;
        _app.ProfilesChanged();
        Fill(_app.ActiveProfile);
    }
}
