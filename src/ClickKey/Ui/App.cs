// SPDX-License-Identifier: GPL-3.0-only
using System.Windows;
using System.Windows.Media;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ClickKey;

internal sealed class App : Application
{
    public static readonly Color Orange = Color.FromRgb(241, 90, 36);

    public App()
    {
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ThemesDictionary { Theme = ApplicationTheme.Dark });
        Resources.MergedDictionaries.Add(new Wpf.Ui.Markup.ControlsDictionary());
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("pack://application:,,,/ClickKey;component/Ui/Styles.xaml") });
    }

    /// <summary>Tema claro/escuro/sistema com a cor de destaque laranja do ícone.</summary>
    private static bool _watching;

    public static void ApplyTheme(string theme, Window? window)
    {
        if (window is not null && _watching) { try { SystemThemeWatcher.UnWatch(window); } catch (InvalidOperationException) { } _watching = false; }
        var applied = theme switch
        {
            "Claro" => ApplicationTheme.Light,
            "Escuro" => ApplicationTheme.Dark,
            _ => ApplicationThemeManager.GetSystemTheme() == SystemTheme.Dark ? ApplicationTheme.Dark : ApplicationTheme.Light,
        };
        ApplicationThemeManager.Apply(applied, WindowBackdropType.Mica, false);
        ApplicationAccentColorManager.Apply(Orange, applied, false, false);
        if (theme != "Sistema" || window is null) return;
        void Watch()
        {
            try { SystemThemeWatcher.Watch(window, WindowBackdropType.Mica, false); _watching = true; }
            catch (InvalidOperationException ex) { AppLog.Write("Tema do sistema: " + ex.Message); }
        }
        if (window.IsLoaded) Watch();
        else window.Loaded += (_, _) => { if (!_watching) Watch(); };
    }
}
