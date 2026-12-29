// SPDX-License-Identifier: GPL-3.0-only
// Comandos desenhados com formas vetoriais próprias (não são imagens nem logótipos de terceiros).
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Wpf.Ui.Controls;
using Button = System.Windows.Controls.Button;
using TextBlock = System.Windows.Controls.TextBlock;

namespace ClickKey;

/// <summary>Botão desenhado: alvo clicável que acende quando o botão físico é premido.</summary>
internal sealed class PadButton : Button
{
    public static readonly DependencyProperty RadiusProperty =
        DependencyProperty.Register(nameof(Radius), typeof(CornerRadius), typeof(PadButton), new(new CornerRadius(999)));
    public static readonly DependencyProperty GlowOpacityProperty =
        DependencyProperty.Register(nameof(GlowOpacity), typeof(double), typeof(PadButton), new(0.0));
    public static readonly DependencyProperty IsSelectedProperty =
        DependencyProperty.Register(nameof(IsSelected), typeof(bool), typeof(PadButton), new(false));

    public CornerRadius Radius { get => (CornerRadius)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public double GlowOpacity { get => (double)GetValue(GlowOpacityProperty); set => SetValue(GlowOpacityProperty, value); }
    public bool IsSelected { get => (bool)GetValue(IsSelectedProperty); set => SetValue(IsSelectedProperty, value); }
    public ButtonId Id { get; init; }
    private DateTime _litAt;

    /// <summary>Animação curta: acende ao premir; apaga ao soltar (fica visível pelo menos 150 ms).</summary>
    public void SetLit(bool down)
    {
        if (down)
        {
            _litAt = DateTime.UtcNow;
            BeginAnimation(GlowOpacityProperty, new DoubleAnimation(0.95, TimeSpan.FromMilliseconds(70)));
        }
        else
        {
            var wait = Math.Max(0, 150 - (DateTime.UtcNow - _litAt).TotalMilliseconds);
            BeginAnimation(GlowOpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(380)) { BeginTime = TimeSpan.FromMilliseconds(wait) });
        }
    }
}

internal enum ControllerKind { PlayLeft, PlayRight, Click }

internal sealed class ControllerView : Viewbox
{
    private const double PlayWidth = 380, PlayHeight = 430, ClickWidth = 260;
    private readonly Canvas _canvas = new();
    private readonly Dictionary<ButtonId, PadButton> _buttons = [];
    private readonly Dictionary<ButtonId, (Border Badge, TextBlock Text)> _badges = [];
    private readonly Border? _marker;
    public ControllerKind Kind { get; }
    public event Action<ButtonId>? ButtonClicked;

    public ControllerView(ControllerKind kind)
    {
        Kind = kind;
        Stretch = Stretch.Uniform;
        StretchDirection = StretchDirection.Both;
        Child = _canvas;
        if (kind == ControllerKind.Click) { BuildClick(); return; }
        _canvas.Width = PlayWidth;
        _canvas.Height = PlayHeight;
        BuildPlayBody();
        _marker = BuildPaddle();
        if (kind == ControllerKind.PlayLeft)
        {
            AddRound(ButtonId.L_Up, 190, 185, 54, BadgeSide.Right);
            AddRound(ButtonId.L_Left, 120, 255, 54, BadgeSide.Below);
            AddRound(ButtonId.L_Right, 260, 255, 54, BadgeSide.Below);
            AddRound(ButtonId.L_Down, 190, 325, 54, BadgeSide.Right);
            AddRound(ButtonId.L_On, 190, 388, 40, BadgeSide.Right, 17);
            AddPill(ButtonId.L_Side, 26, 140, 78, 34, BadgeSide.Below);
        }
        else
        {
            AddRound(ButtonId.R_Y, 190, 185, 54, BadgeSide.Left);
            AddRound(ButtonId.R_Z, 120, 255, 54, BadgeSide.Below);
            AddRound(ButtonId.R_A, 260, 255, 54, BadgeSide.Below);
            AddRound(ButtonId.R_B, 190, 325, 54, BadgeSide.Left);
            AddRound(ButtonId.R_On, 190, 388, 40, BadgeSide.Left, 17);
            AddPill(ButtonId.R_Side, PlayWidth - 26 - 78, 140, 78, 34, BadgeSide.Below);
        }
    }

    private enum BadgeSide { Right, Left, Below, Above }

    private void BuildPlayBody()
    {
        // Corpo em forma de ovo, com uma ligeira assimetria para o lado de fora.
        var body = new System.Windows.Shapes.Path
        {
            Data = Geometry.Parse("M 190,108 C 302,108 354,190 354,272 C 354,362 282,424 190,424 C 98,424 26,362 26,272 C 26,190 78,108 190,108 Z"),
            StrokeThickness = 1.5,
            IsHitTestVisible = false,
        };
        body.SetResourceReference(Shape.FillProperty, "CardBackgroundFillColorSecondaryBrush");
        body.SetResourceReference(Shape.StrokeProperty, "ControlStrokeColorDefaultBrush");
        _canvas.Children.Add(body);
        // Haste de fixação ao guiador, só decorativa.
        var stem = new System.Windows.Shapes.Path { Data = Geometry.Parse("M 168,96 L 212,96 L 206,110 L 174,110 Z"), IsHitTestVisible = false };
        stem.SetResourceReference(Shape.FillProperty, "ControlStrokeColorDefaultBrush");
        _canvas.Children.Add(stem);
    }

    /// <summary>Patilha: duas metades clicáveis (para dentro / para fora) e um indicador da posição detetada.</summary>
    private Border BuildPaddle()
    {
        const double left = 70, top = 40, width = 240, height = 50;
        var right = Kind == ControllerKind.PlayRight;
        // No comando esquerdo, «para dentro» é para a direita (centro da bicicleta); no direito, para a esquerda.
        var (first, second) = right ? (ButtonId.R_PaddleIn, ButtonId.R_PaddleOut) : (ButtonId.L_PaddleOut, ButtonId.L_PaddleIn);
        AddButton(first, left, top, width / 2, height, new CornerRadius(25, 0, 0, 25), right ? "‹ dentro" : "‹ fora", 15, BadgeSide.Above);
        AddButton(second, left + width / 2, top, width / 2, height, new CornerRadius(0, 25, 25, 0), right ? "fora ›" : "dentro ›", 15, BadgeSide.Above);
        var marker = new Border { Width = 6, Height = height + 12, CornerRadius = new CornerRadius(3), IsHitTestVisible = false, Opacity = 0.0 };
        marker.SetResourceReference(Border.BackgroundProperty, "TextFillColorPrimaryBrush");
        Canvas.SetLeft(marker, left + width / 2 - 3);
        Canvas.SetTop(marker, top - 6);
        _canvas.Children.Add(marker);
        return marker;
    }

    private void BuildClick()
    {
        _canvas.Width = ClickWidth;
        _canvas.Height = PlayHeight;
        var body = new Border { Width = 150, Height = 300, CornerRadius = new CornerRadius(75), BorderThickness = new Thickness(1.5), IsHitTestVisible = false };
        body.SetResourceReference(Border.BackgroundProperty, "CardBackgroundFillColorSecondaryBrush");
        body.SetResourceReference(Border.BorderBrushProperty, "ControlStrokeColorDefaultBrush");
        Canvas.SetLeft(body, 30);
        Canvas.SetTop(body, 110);
        _canvas.Children.Add(body);
        AddRound(ButtonId.C_Plus, 105, 200, 84, BadgeSide.Right, 40);
        AddRound(ButtonId.C_Minus, 105, 320, 84, BadgeSide.Right, 40);
    }

    private void AddRound(ButtonId id, double cx, double cy, double size, BadgeSide side, double fontSize = 26) =>
        AddButton(id, cx - size / 2, cy - size / 2, size, size, new CornerRadius(size / 2), ButtonInfo.Symbol(id), fontSize, side);

    private void AddPill(ButtonId id, double x, double y, double w, double h, BadgeSide side) =>
        AddButton(id, x, y, w, h, new CornerRadius(h / 2), "SB", 15, side);

    private void AddButton(ButtonId id, double x, double y, double w, double h, CornerRadius radius, string symbol, double fontSize, BadgeSide side)
    {
        var button = new PadButton
        {
            Id = id, Width = w, Height = h, Radius = radius, FontSize = fontSize,
            Content = new TextBlock { Text = symbol, IsHitTestVisible = false },
            ToolTip = ButtonInfo.Title(id),
        };
        button.Click += (_, _) => ButtonClicked?.Invoke(id);
        AutomationProperties.SetName(button, ButtonInfo.Title(id));
        Canvas.SetLeft(button, x);
        Canvas.SetTop(button, y);
        _canvas.Children.Add(button);
        _buttons[id] = button;

        var text = new TextBlock { FontSize = 17, FontWeight = FontWeights.SemiBold, Text = "—" };
        text.SetResourceReference(TextBlock.ForegroundProperty, "TextFillColorPrimaryBrush");
        var badge = new Border { Child = text };
        badge.SetResourceReference(StyleProperty, "Badge");
        switch (side)
        {
            case BadgeSide.Right: Canvas.SetLeft(badge, x + w + 6); Canvas.SetTop(badge, y + h / 2 - 13); break;
            case BadgeSide.Left: Canvas.SetRight(badge, _canvas.Width - x + 6); Canvas.SetTop(badge, y + h / 2 - 13); break;
            case BadgeSide.Below:
                // Centrado por baixo: a largura só é conhecida depois da medição.
                Canvas.SetTop(badge, y + h + 4);
                badge.SizeChanged += (_, _) => Canvas.SetLeft(badge, x + w / 2 - badge.ActualWidth / 2);
                Canvas.SetLeft(badge, x);
                break;
            case BadgeSide.Above:
                Canvas.SetTop(badge, y - 32);
                badge.SizeChanged += (_, _) => Canvas.SetLeft(badge, x + w / 2 - badge.ActualWidth / 2);
                Canvas.SetLeft(badge, x);
                break;
        }
        _canvas.Children.Add(badge);
        _badges[id] = (badge, text);
    }

    public IEnumerable<PadButton> Buttons => _buttons.Values;

    public void SetMapping(Profile profile)
    {
        foreach (var (id, (badge, text)) in _badges)
        {
            var mapping = profile.Get(id);
            text.Text = mapping.Badge();
            badge.Opacity = mapping.IsActive ? 1 : 0.55;
            AutomationProperties.SetName(_buttons[id], $"{ButtonInfo.Title(id)}: {mapping.Describe()}. Abrir editor.");
            _buttons[id].ToolTip = $"{ButtonInfo.Title(id)}\n{mapping.Describe()}";
        }
    }

    public void SetLit(ButtonId id, bool down)
    {
        if (_buttons.TryGetValue(id, out var b)) b.SetLit(down);
    }

    public void SetSelected(ButtonId? id)
    {
        foreach (var b in _buttons.Values) b.IsSelected = b.Id == id;
    }

    /// <summary>Posição analógica da patilha (−100…+100): o indicador mostra a direção detetada.</summary>
    public void SetPaddle(int value)
    {
        if (_marker is null) return;
        var clamped = Math.Clamp(value, -100, 100);
        Canvas.SetLeft(_marker, 70 + 120 - 3 + clamped * 1.2);
        _marker.Opacity = clamped == 0 ? 0 : 0.9;
    }

    public bool Contains(ButtonId id) => _buttons.ContainsKey(id);
}
