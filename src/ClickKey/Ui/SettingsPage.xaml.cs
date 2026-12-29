// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace ClickKey;

public partial class SettingsPage : Page
{
    private readonly AppController _app = AppController.Instance;
    private bool _loading = true;

    public SettingsPage()
    {
        InitializeComponent();
        var s = _app.Settings;
        GameOnly.IsChecked = s.ZwiftOnly;
        Fw1.Value = s.PaddleThreshold;
        Fw2.Value = s.PaddleThresholdFw2;
        StartWithWindows.IsChecked = s.StartWithWindows;
        MinimizeToTray.IsChecked = s.MinimizeToTray;
        Theme.SelectedIndex = s.Theme switch { "Claro" => 1, "Escuro" => 2, _ => 0 };
        AboutText.Text =
            "ClickKey 2.0.0 · Windows x64 · Click V1 e Zwift Play (firmware 1.x e 2.x)\n\n" +
            "Aplicação independente, sem afiliação à Zwift, ao MyWhoosh ou ao BikeControl. Sem nuvem, contas, telemetria ou compras.\n" +
            "Protocolos adaptados do BikeControl (Jonas Bark e colaboradores), versão GPL-3.0 da tag gpl3. Nova implementação C#.\n" +
            "Interface com WPF-UI (licença MIT).\n\n" +
            "Software livre sob GPL-3.0-only. Podes redistribuir e modificar nos termos da licença. Sem garantia.\n" +
            "O instalador inclui o código completo e os avisos de terceiros.";
        UpdateLabels();
        _loading = false;
    }

    private void UpdateLabels()
    {
        Fw1Value.Text = ((int)Fw1.Value).ToString();
        Fw2Value.Text = ((int)Fw2.Value).ToString();
    }

    private void OnGameOnly(object sender, RoutedEventArgs e)
    {
        _app.Settings.ZwiftOnly = GameOnly.IsChecked == true;
        AppLog.Write(_app.Settings.ZwiftOnly ? "Destino: apenas o jogo em primeiro plano." : "Modo de teste: as teclas vão para a janela ativa.");
        _app.Engine.ReleaseAll("o destino mudou");
        _app.RequestSave();
    }

    private void OnThreshold(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Fw1Value is null || Fw2Value is null) return;
        UpdateLabels();
        if (_loading) return;
        _app.Settings.PaddleThreshold = (int)Fw1.Value;
        _app.Settings.PaddleThresholdFw2 = (int)Fw2.Value;
        _app.RequestSave();
    }

    private void OnStartWithWindows(object sender, RoutedEventArgs e) => _app.SetStartWithWindows(StartWithWindows.IsChecked == true);

    private void OnMinimizeToTray(object sender, RoutedEventArgs e)
    {
        _app.Settings.MinimizeToTray = MinimizeToTray.IsChecked == true;
        _app.RequestSave();
    }

    private void OnTheme(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        _app.Settings.Theme = Theme.SelectedIndex switch { 1 => "Claro", 2 => "Escuro", _ => "Sistema" };
        _app.RequestSave();
        App.ApplyTheme(_app.Settings.Theme, Window.GetWindow(this));
    }

    private static void Open(string file)
    {
        var path = Path.Combine(AppContext.BaseDirectory, file);
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { AppLog.Write("Não foi possível abrir " + file + ": " + ex.Message); }
    }

    private void OnLicense(object sender, RoutedEventArgs e) => Open("LICENSE.txt");
    private void OnAttributions(object sender, RoutedEventArgs e) => Open("ATRIBUICOES.txt");
    private void OnReadme(object sender, RoutedEventArgs e) => Open("LEIA-ME.txt");
}
