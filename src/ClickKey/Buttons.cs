// SPDX-License-Identifier: GPL-3.0-only
// Modelo comum de botões: os IDs são os mesmos para o firmware 1.x e 2.x dos Play,
// para que a interface e o motor de ações não precisem de saber qual o firmware.
namespace ClickKey;

internal enum DeviceKind
{
    ClickV1,
    PlayLeft,
    PlayRight,
    /// <summary>Play com firmware 2.x (protocolo do Zwift Ride, byte 0x0E no anúncio).</summary>
    PlayFw2,
}

internal enum ButtonId
{
    L_Up, L_Down, L_Left, L_Right, L_On, L_Side, L_PaddleIn, L_PaddleOut,
    R_Y, R_Z, R_A, R_B, R_On, R_Side, R_PaddleIn, R_PaddleOut,
    C_Plus, C_Minus,
}

/// <summary>Conjunto imutável de botões premidos (um bit por <see cref="ButtonId"/>).</summary>
internal readonly record struct ButtonSet(uint Bits)
{
    public static readonly ButtonSet Empty = new(0);
    public static ButtonSet Of(params ButtonId[] ids)
    {
        var bits = 0u;
        foreach (var id in ids) bits |= 1u << (int)id;
        return new(bits);
    }
    public bool Contains(ButtonId id) => (Bits & (1u << (int)id)) != 0;
    public ButtonSet With(ButtonId id) => new(Bits | (1u << (int)id));
    public ButtonSet Without(ButtonId id) => new(Bits & ~(1u << (int)id));
    public ButtonSet Union(ButtonSet other) => new(Bits | other.Bits);
    public ButtonSet Except(ButtonSet other) => new(Bits & ~other.Bits);
    public bool IsEmpty => Bits == 0;
    public IEnumerable<ButtonId> Items()
    {
        foreach (var id in Enum.GetValues<ButtonId>()) if (Contains(id)) yield return id;
    }
    public override string ToString() => IsEmpty ? "(nenhum)" : string.Join(", ", Items());
}

/// <summary>Transições de estado: substitui o PressTracker da v02 para N botões.</summary>
internal sealed class ButtonTracker
{
    private ButtonSet _previous;
    public ButtonSet Current => _previous;
    /// <summary>Devolve os botões que passaram a premidos e os que foram soltos. Repetições não geram eventos.</summary>
    public (ButtonSet Pressed, ButtonSet Released) Update(ButtonSet current)
    {
        var pressed = current.Except(_previous);
        var released = _previous.Except(current);
        _previous = current;
        return (pressed, released);
    }
    public void Reset() => _previous = ButtonSet.Empty;
}

internal static class ButtonInfo
{
    public static readonly ButtonId[] PlayLeft =
        [ButtonId.L_Up, ButtonId.L_Down, ButtonId.L_Left, ButtonId.L_Right, ButtonId.L_On, ButtonId.L_Side, ButtonId.L_PaddleIn, ButtonId.L_PaddleOut];
    public static readonly ButtonId[] PlayRight =
        [ButtonId.R_Y, ButtonId.R_Z, ButtonId.R_A, ButtonId.R_B, ButtonId.R_On, ButtonId.R_Side, ButtonId.R_PaddleIn, ButtonId.R_PaddleOut];
    public static readonly ButtonId[] Click = [ButtonId.C_Plus, ButtonId.C_Minus];

    public static bool IsPlay(ButtonId id) => id <= ButtonId.R_PaddleOut;
    public static bool IsLeft(ButtonId id) => id <= ButtonId.L_PaddleOut;

    public static string Controller(ButtonId id) =>
        id <= ButtonId.L_PaddleOut ? "Play esquerdo" : id <= ButtonId.R_PaddleOut ? "Play direito" : "Click V1";

    /// <summary>Símbolo curto desenhado no botão.</summary>
    public static string Symbol(ButtonId id) => id switch
    {
        ButtonId.L_Up => "↑", ButtonId.L_Down => "↓", ButtonId.L_Left => "←", ButtonId.L_Right => "→",
        ButtonId.R_Y => "Y", ButtonId.R_Z => "Z", ButtonId.R_A => "A", ButtonId.R_B => "B",
        ButtonId.L_On or ButtonId.R_On => "⏻",
        ButtonId.L_Side or ButtonId.R_Side => "SB",
        ButtonId.L_PaddleIn or ButtonId.R_PaddleIn => "P·dentro",
        ButtonId.L_PaddleOut or ButtonId.R_PaddleOut => "P·fora",
        ButtonId.C_Plus => "+", ButtonId.C_Minus => "−",
        _ => id.ToString(),
    };

    /// <summary>Nome legível, por exemplo «seta ↑» ou «patilha para dentro».</summary>
    public static string Name(ButtonId id) => id switch
    {
        ButtonId.L_Up => "seta ↑", ButtonId.L_Down => "seta ↓", ButtonId.L_Left => "seta ←", ButtonId.L_Right => "seta →",
        ButtonId.R_Y => "Y", ButtonId.R_Z => "Z", ButtonId.R_A => "A", ButtonId.R_B => "B",
        ButtonId.L_On or ButtonId.R_On => "ligar",
        ButtonId.L_Side or ButtonId.R_Side => "botão lateral (SB)",
        ButtonId.L_PaddleIn or ButtonId.R_PaddleIn => "patilha para dentro",
        ButtonId.L_PaddleOut or ButtonId.R_PaddleOut => "patilha para fora",
        ButtonId.C_Plus => "+", ButtonId.C_Minus => "−",
        _ => id.ToString(),
    };

    /// <summary>Título do editor: «Play direito · A».</summary>
    public static string Title(ButtonId id) => Controller(id) + " · " + Name(id);

    public static string KindName(DeviceKind kind) => kind switch
    {
        DeviceKind.ClickV1 => "Click V1",
        DeviceKind.PlayLeft => "Play esquerdo",
        DeviceKind.PlayRight => "Play direito",
        DeviceKind.PlayFw2 => "Play (firmware 2.x)",
        _ => kind.ToString(),
    };

    public static bool IsPlay(DeviceKind kind) => kind is DeviceKind.PlayLeft or DeviceKind.PlayRight or DeviceKind.PlayFw2;
}
