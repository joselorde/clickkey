// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MessageBox = System.Windows.MessageBox;

namespace ClickKey;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        if (args.Contains("--self-test")) return SelfTests.Run(args);
        if (args.Contains("--input-test")) return SelfTests.InputTest(args);
        var dataDir = Array.IndexOf(args, "--data-dir");
        if (dataDir >= 0 && dataDir + 1 < args.Length) Settings.UseDirectory(args[dataDir + 1]);
        var render = Array.IndexOf(args, "--render-preview");
        var preview = render >= 0 || args.Contains("--preview");

        Mutex? single = null;
        EventWaitHandle? showSignal = null;
        if (!preview)
        {
            // O mesmo nome da v02: as duas versões nunca correm ao mesmo tempo (disputariam o Click).
            single = new Mutex(true, "Local\\ClickKey-v1-" + Environment.UserName, out var first);
            if (!first)
            {
                if (EventWaitHandle.TryOpenExisting("Local\\ClickKey-mostrar-" + Environment.UserName, out var existing)) { existing.Set(); existing.Dispose(); }
                else MessageBox.Show("O ClickKey já está aberto. Procura o ícone junto ao relógio do Windows.", "ClickKey");
                return 0;
            }
            showSignal = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\ClickKey-mostrar-" + Environment.UserName);
        }

        var app = new App();
        var controller = new AppController(app.Dispatcher, preview);
        app.DispatcherUnhandledException += (_, e) =>
        {
            controller.EmergencyRelease();
            AppLog.Write(e.Exception.ToString());
            e.Handled = true;
            if (preview)
            {
                // Sem caixas de diálogo na pré-visualização: o erro fica num ficheiro e a app termina.
                File.AppendAllText(Path.Combine(Path.GetTempPath(), "ClickKey-preview-erro.txt"), e.Exception + Environment.NewLine);
                app.Shutdown(2);
                return;
            }
            MessageBox.Show("Ocorreu um erro: " + e.Exception.Message + "\n\nTodas as teclas foram soltas. O diagnóstico foi guardado na pasta de definições.",
                "ClickKey", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            controller.EmergencyRelease();
            AppLog.Write(e.ExceptionObject.ToString() ?? "Erro desconhecido");
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { AppLog.Write(e.Exception.ToString()); e.SetObserved(); };
        AppDomain.CurrentDomain.ProcessExit += (_, _) => controller.EmergencyRelease();

        var window = new MainWindow();
        App.ApplyTheme(controller.Settings.Theme, window);
        if (preview) PreparePreview(controller, window);
        else
        {
            var tray = new Tray(window, controller);
            window.Tray = tray;
            var listener = new Thread(() =>
            {
                while (showSignal!.WaitOne()) app.Dispatcher.BeginInvoke(tray.ShowWindow);
            }) { IsBackground = true, Name = "ClickKey-mostrar" };
            listener.Start();
        }

        var started = false;
        void StartOnce() { if (!started) { started = true; controller.Start(); } }
        var smoke = Array.IndexOf(args, "--smoke-exit");
        if (smoke >= 0 && smoke + 1 < args.Length && int.TryParse(args[smoke + 1], out var seconds))
        {
            // Teste de fumo: corre normalmente e sai pelo mesmo caminho do menu «Sair», fora do ecrã.
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                AppLog.Write("Teste de fumo: a sair.");
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = SystemParameters.VirtualScreenLeft - 4000;
                window.ShowActivated = false;
                window.Show();
                window.Close();
            };
            timer.Start();
        }
        if (render >= 0 && render + 1 < args.Length) window.Loaded += async (_, _) => await RenderPreviewAsync(window, args[render + 1], args.Contains("--dark") ? "Escuro" : "Claro");
        if (args.Contains("--minimized") && !preview)
        {
            app.MainWindow = window;
            app.Dispatcher.BeginInvoke(StartOnce);
            window.Loaded += (_, _) => StartOnce();
            var code = app.Run();
            GC.KeepAlive(single);
            return code;
        }
        window.Loaded += (_, _) => StartOnce();
        var result = app.Run(window);
        GC.KeepAlive(single);
        return result;
    }

    /// <summary>Pré-visualização sem Bluetooth: definições temporárias e comandos fictícios.</summary>
    private static void PreparePreview(AppController controller, MainWindow window)
    {
        window.Title = "ClickKey · pré-visualização";
        // Fora do ecrã: a pré-visualização não deve aparecer nem roubar o foco.
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Left = SystemParameters.VirtualScreenLeft - 4000;
        window.Top = 0;
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Root.SetResourceReference(System.Windows.Controls.Panel.BackgroundProperty, "ApplicationBackgroundBrush");
        var devices = new[]
        {
            new ClickDevice(0xF1A0B0C0D0E1, "Zwift Click", -58, Windows.Devices.Bluetooth.BluetoothAddressType.Random, DeviceKind.ClickV1),
            new ClickDevice(0xF1A0B0C0D0E2, "Zwift Play", -61, Windows.Devices.Bluetooth.BluetoothAddressType.Random, DeviceKind.PlayLeft),
            new ClickDevice(0xF1A0B0C0D0E3, "Zwift Play", -64, Windows.Devices.Bluetooth.BluetoothAddressType.Random, DeviceKind.PlayRight),
        };
        foreach (var d in devices)
        {
            var slot = controller.Devices.Remember(d);
            slot.State = LinkState.Connected;
            slot.Status = "Ligado";
            slot.Battery = d.Kind == DeviceKind.ClickV1 ? 92 : 78;
            slot.Firmware = d.Kind == DeviceKind.ClickV1 ? "1.1.0" : "1.3.1";
        }
        controller.Devices.Slots[1].LeftPaddle = 100;
        controller.SelectProfile(controller.Settings.MyWhooshProfile);
    }

    private static async Task RenderPreviewAsync(MainWindow window, string directory, string theme)
    {
        Directory.CreateDirectory(directory);
        App.ApplyTheme(theme, window);
        var suffix = theme == "Escuro" ? "-escuro" : "";
        var pages = new (Type Page, string Name)[]
        {
            (typeof(RidePage), "andar"), (typeof(DevicesPage), "comandos"), (typeof(ProfilesPage), "perfis"),
            (typeof(SettingsPage), "definicoes"), (typeof(DiagnosticsPage), "diagnostico"),
        };
        foreach (var size in new[] { (1000.0, 700.0), (1220.0, 840.0) })
        {
            window.Width = size.Item1;
            window.Height = size.Item2;
            foreach (var (page, name) in pages)
            {
                window.NavigateTo(page);
                await Task.Delay(700);
                Save(window, Path.Combine(directory, $"{name}-{size.Item1:0}x{size.Item2:0}{suffix}.png"), 1.0);
            }
            window.NavigateTo(typeof(RidePage));
            await Task.Delay(400);
            if (FindRide(window) is { } ride)
            {
                ride.PreviewLit(ButtonId.L_Left);
                ride.PreviewLit(ButtonId.R_PaddleOut);
                await Task.Delay(300);
                Save(window, Path.Combine(directory, $"andar-aceso-{size.Item1:0}x{size.Item2:0}{suffix}.png"), 1.0);
                ride.PreviewEditor(ButtonId.L_Left);
                await Task.Delay(500);
                Save(window, Path.Combine(directory, $"editor-{size.Item1:0}x{size.Item2:0}{suffix}.png"), 1.0);
                if (size.Item1 == 1000) Save(window, Path.Combine(directory, $"editor-1000x700-200pct{suffix}.png"), 2.0);
                ride.PreviewClose();
            }
        }
        window.Close();
    }

    private static RidePage? FindRide(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is RidePage r) return r;
            if (FindRide(child) is { } found) return found;
        }
        return null;
    }

    private static void Save(MainWindow window, string file, double scale)
    {
        var root = window.Root;
        var w = (int)Math.Ceiling(root.ActualWidth * scale);
        var h = (int)Math.Ceiling(root.ActualHeight * scale);
        var bitmap = new RenderTargetBitmap(w, h, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(root);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
