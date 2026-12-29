// SPDX-License-Identifier: GPL-3.0-only
// Campo «Carrega na tecla que queres…». As teclas capturadas nunca são registadas no diagnóstico.
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClickKey;

internal sealed class KeyCaptureBox : Border
{
    private readonly TextBlock _text = new() { FontSize = 15, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _hint = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
    private KeyStroke? _stroke;
    public bool Capturing { get; private set; }
    public string Label { get; set; } = "Tecla";
    /// <summary>Nova tecla (ou null quando limpa com Backspace).</summary>
    public event Action<KeyStroke?>? Captured;

    public KeyCaptureBox()
    {
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Hand;
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1.5);
        Padding = new Thickness(14, 10, 14, 10);
        MinHeight = 46;
        SetResourceReference(BackgroundProperty, "ControlFillColorDefaultBrush");
        SetResourceReference(BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        _text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        _hint.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorTertiaryBrush");
        var dock = new DockPanel();
        DockPanel.SetDock(_hint, Dock.Right);
        dock.Children.Add(_hint);
        dock.Children.Add(_text);
        Child = dock;
        KeyboardNavigation.SetIsTabStop(this, true);
        MouseLeftButtonDown += (_, e) => { Focus(); Begin(); e.Handled = true; };
        LostKeyboardFocus += (_, _) => End();
        GotKeyboardFocus += (_, _) => UpdateVisual();
        PreviewKeyDown += OnKey;
        UpdateVisual();
    }

    public KeyStroke? Stroke { get => _stroke; set { _stroke = value; UpdateVisual(); } }

    public void Begin()
    {
        Capturing = true;
        UpdateVisual();
    }

    private void End()
    {
        Capturing = false;
        UpdateVisual();
    }

    private static bool IsModifierKey(Key k) => k is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift
        or Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin;

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (!Capturing)
        {
            // Fora do modo de captura o teclado navega normalmente; Enter ou Espaço começam a captura.
            if (key is Key.Enter or Key.Space) { Begin(); e.Handled = true; }
            return;
        }
        e.Handled = true;
        if (IsModifierKey(key)) return; // espera pela tecla principal
        if (key == Key.Escape) { End(); return; }
        if (key == Key.Back) { _stroke = null; End(); Captured?.Invoke(null); return; }
        var vk = (ushort)KeyInterop.VirtualKeyFromKey(key);
        if (!KeyChoice.IsKnown(vk))
        {
            _hint.Text = "Tecla não suportada";
            return;
        }
        var mods = System.Windows.Input.Keyboard.Modifiers;
        _stroke = new KeyStroke(vk, mods.HasFlag(ModifierKeys.Control), mods.HasFlag(ModifierKeys.Shift), mods.HasFlag(ModifierKeys.Alt));
        End();
        Captured?.Invoke(_stroke);
    }

    private void UpdateVisual()
    {
        if (Capturing)
        {
            _text.Text = "Carrega na tecla que queres…";
            _hint.Text = "Esc cancela · Backspace limpa";
            SetResourceReference(BorderBrushProperty, "ClickKeyOrangeBrush");
        }
        else
        {
            _text.Text = _stroke?.ToString() ?? "Nenhuma tecla";
            _hint.Text = IsKeyboardFocused ? "Enter para capturar" : "Clica para capturar";
            SetResourceReference(BorderBrushProperty, IsKeyboardFocused ? "TextFillColorPrimaryBrush" : "ControlStrokeColorDefaultBrush");
        }
        AutomationProperties.SetName(this, $"{Label}: {(_stroke?.ToString() ?? "nenhuma")}. Carrega em Enter e depois na tecla que queres. Esc cancela, Backspace limpa.");
    }
}
