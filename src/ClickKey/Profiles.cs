// SPDX-License-Identifier: GPL-3.0-only
// Perfis e ações por botão. Teclas do MyWhoosh tiradas do mapa de teclado do BikeControl,
// tag gpl3 (lib/utils/keymap/apps/my_whoosh.dart, GPL-3.0). Todas [CONFIRMAR] no MyWhoosh.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickKey;

internal enum ActionType { None, Tap, Hold }

internal sealed class ButtonMapping
{
    public ActionType Type { get; set; } = ActionType.None;
    public KeyStroke? Key { get; set; }
    /// <summary>Ação opcional se houver 2 pressões em menos de 300 ms (só com Toque).</summary>
    public KeyStroke? DoubleTap { get; set; }
    /// <summary>Ação opcional se o botão ficar premido mais de 550 ms (só com Toque).</summary>
    public KeyStroke? LongPress { get; set; }
    /// <summary>Identificador da ação MyWhoosh escolhida, se houver (só para mostrar o nome).</summary>
    public string? Preset { get; set; }

    public static ButtonMapping None() => new();
    public static ButtonMapping Tap(ushort vk, string? preset = null) => new() { Type = ActionType.Tap, Key = new(vk), Preset = preset };
    public static ButtonMapping Hold(ushort vk, string? preset = null) => new() { Type = ActionType.Hold, Key = new(vk), Preset = preset };
    public ButtonMapping Clone() => new() { Type = Type, Key = Key, DoubleTap = DoubleTap, LongPress = LongPress, Preset = Preset };

    public bool IsActive => Type != ActionType.None && Key is not null;

    /// <summary>Texto do distintivo do botão desenhado.</summary>
    public string Badge()
    {
        if (!IsActive) return "—";
        var text = Key!.Short();
        if (Type == ActionType.Hold) text += " ⏷";
        if (DoubleTap is not null || LongPress is not null) text += " +";
        return text;
    }

    public string Describe()
    {
        if (!IsActive) return "Nenhuma";
        var preset = MyWhooshActions.Find(Preset);
        var main = preset is not null && preset.Key == Key && preset.Type == Type ? preset.Name
            : (Type == ActionType.Hold ? "Manter premido " : "Toque ") + Key;
        if (DoubleTap is not null) main += " · duplo toque " + DoubleTap;
        if (LongPress is not null) main += " · pressão longa " + LongPress;
        return main;
    }
}

internal sealed class Profile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Perfil";
    /// <summary>«Zwift», «MyWhoosh» ou «Personalizado». Define o que «Repor predefinições» faz.</summary>
    public string Base { get; set; } = "Personalizado";
    /// <summary>Processos de destino: a janela ativa tem de pertencer a um deles para enviar teclas.</summary>
    public List<string> Targets { get; set; } = [];
    /// <summary>Escolhido automaticamente quando a janela em primeiro plano é um dos destinos.</summary>
    public bool Auto { get; set; } = true;
    public Dictionary<string, ButtonMapping> Buttons { get; set; } = [];

    public ButtonMapping Get(ButtonId id) => Buttons.TryGetValue(id.ToString(), out var m) ? m : ButtonMapping.None();
    public void Set(ButtonId id, ButtonMapping mapping) => Buttons[id.ToString()] = mapping;
    public bool IsTarget(string process) => Targets.Any(t => t.Trim().Equals(process, StringComparison.OrdinalIgnoreCase));
    public string TargetName => Base == "Zwift" ? "Zwift" : Base == "MyWhoosh" ? "MyWhoosh" : "jogo";

    public Profile Clone(string? newName = null) => new()
    {
        Id = Guid.NewGuid().ToString("N"),
        Name = newName ?? Name,
        Base = Base,
        Targets = [.. Targets],
        Auto = false,
        Buttons = Buttons.ToDictionary(p => p.Key, p => p.Value.Clone()),
    };
}

internal sealed record MyWhooshAction(string Id, string Name, KeyStroke Key, ActionType Type)
{
    public override string ToString() => Name;
}

internal static class MyWhooshActions
{
    // [CONFIRMAR] todas as teclas no MyWhoosh do utilizador (ver PENDENTES.md).
    public static readonly MyWhooshAction[] All =
    [
        new("steer-left", "Virar à esquerda (A, manter)", new(0x41), ActionType.Hold),
        new("steer-right", "Virar à direita (D, manter)", new(0x44), ActionType.Hold),
        new("shift-up", "Mudança acima, mais dura (K)", new(0x4b), ActionType.Tap),
        new("shift-down", "Mudança abaixo, mais leve (I)", new(0x49), ActionType.Tap),
        new("nav-up", "Navegar: seta ↑", new(0x26), ActionType.Tap),
        new("nav-down", "Navegar: seta ↓", new(0x28), ActionType.Tap),
        new("nav-left", "Navegar: seta ←", new(0x25), ActionType.Tap),
        new("nav-right", "Navegar: seta →", new(0x27), ActionType.Tap),
        new("confirm", "Confirmar (Enter)", new(0x0d), ActionType.Tap),
        new("back", "Voltar (Esc)", new(0x1b), ActionType.Tap),
        new("toggle-ui", "Esconder/mostrar interface (H)", new(0x48), ActionType.Tap),
        new("emote-1", "Emote 1 (1)", new(0x31), ActionType.Tap),
        new("emote-2", "Emote 2 (2)", new(0x32), ActionType.Tap),
        new("emote-3", "Emote 3 (3)", new(0x33), ActionType.Tap),
        new("emote-4", "Emote 4 (4)", new(0x34), ActionType.Tap),
        new("emote-5", "Emote 5 (5)", new(0x35), ActionType.Tap),
        new("emote-6", "Emote 6 (6)", new(0x36), ActionType.Tap),
        new("emote-7", "Emote 7 (7)", new(0x37), ActionType.Tap),
    ];
    public static MyWhooshAction? Find(string? id) => id is null ? null : All.FirstOrDefault(a => a.Id == id);
    public static ButtonMapping Map(string id)
    {
        var a = Find(id) ?? throw new ArgumentException(id);
        return new ButtonMapping { Type = a.Type, Key = a.Key, Preset = a.Id };
    }
}

internal static class ProfileDefaults
{
    public const string ZwiftId = "zwift";
    public const string MyWhooshId = "mywhoosh";
    public static readonly string[] ZwiftProcesses = ["ZwiftApp", "Zwift"];
    // Confirmado em 29/11/2026 com Get-Process e o MyWhoosh aberto no PC do utilizador:
    // processo «MyWhoosh», dono da janela «MyWhoosh» (Microsoft Store, MyWhooshTechnologyService 6.3.2.0).
    public static readonly string[] MyWhooshProcesses = ["MyWhoosh"];

    /// <summary>Perfil Zwift: exatamente a v02. Toque com as teclas PlusKey/MinusKey; Play sem ação.</summary>
    public static Profile Zwift(ushort plusKey = 0x41, ushort minusKey = 0x42)
    {
        var p = new Profile { Id = ZwiftId, Name = "Zwift", Base = "Zwift", Targets = [.. ZwiftProcesses], Auto = true };
        foreach (var id in ButtonInfo.PlayLeft.Concat(ButtonInfo.PlayRight)) p.Set(id, ButtonMapping.None());
        p.Set(ButtonId.C_Plus, ButtonMapping.Tap(plusKey));
        p.Set(ButtonId.C_Minus, ButtonMapping.Tap(minusKey));
        return p;
    }

    /// <summary>Perfil MyWhoosh (secção 6.4).</summary>
    public static Profile MyWhoosh()
    {
        var p = new Profile { Id = MyWhooshId, Name = "MyWhoosh", Base = "MyWhoosh", Targets = [.. MyWhooshProcesses], Auto = true };
        p.Set(ButtonId.L_Left, MyWhooshActions.Map("steer-left"));
        p.Set(ButtonId.L_Right, MyWhooshActions.Map("steer-right"));
        p.Set(ButtonId.L_Up, MyWhooshActions.Map("nav-up"));
        p.Set(ButtonId.L_Down, MyWhooshActions.Map("nav-down"));
        p.Set(ButtonId.L_Side, MyWhooshActions.Map("shift-down"));
        p.Set(ButtonId.R_Side, MyWhooshActions.Map("shift-up"));
        p.Set(ButtonId.L_PaddleIn, MyWhooshActions.Map("shift-down"));
        p.Set(ButtonId.L_PaddleOut, MyWhooshActions.Map("shift-down"));
        p.Set(ButtonId.R_PaddleIn, MyWhooshActions.Map("shift-up"));
        p.Set(ButtonId.R_PaddleOut, MyWhooshActions.Map("shift-up"));
        p.Set(ButtonId.R_A, MyWhooshActions.Map("confirm"));
        p.Set(ButtonId.R_B, MyWhooshActions.Map("back"));
        p.Set(ButtonId.R_Y, MyWhooshActions.Map("nav-up"));
        p.Set(ButtonId.R_Z, MyWhooshActions.Map("emote-1"));
        p.Set(ButtonId.L_On, MyWhooshActions.Map("toggle-ui"));
        p.Set(ButtonId.R_On, MyWhooshActions.Map("toggle-ui"));
        // O Click V1 não é usado neste modo, mas os botões podem ser atribuídos.
        p.Set(ButtonId.C_Plus, ButtonMapping.None());
        p.Set(ButtonId.C_Minus, ButtonMapping.None());
        return p;
    }

    public static Profile ResetToDefaults(Profile profile, ushort plusKey, ushort minusKey)
    {
        var fresh = profile.Base switch
        {
            "Zwift" => Zwift(plusKey, minusKey),
            "MyWhoosh" => MyWhoosh(),
            _ => new Profile(),
        };
        profile.Buttons = fresh.Buttons;
        if (profile.Base is "Zwift" or "MyWhoosh") profile.Targets = fresh.Targets;
        return profile;
    }

    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string Export(Profile profile) => JsonSerializer.Serialize(profile, Json);
    public static Profile Import(string json)
    {
        var p = JsonSerializer.Deserialize<Profile>(json, Json) ?? throw new InvalidOperationException("Ficheiro de perfil vazio.");
        p.Id = Guid.NewGuid().ToString("N");
        p.Auto = false;
        p.Buttons = p.Buttons.Where(b => Enum.TryParse<ButtonId>(b.Key, out _)).ToDictionary(b => b.Key, b => b.Value);
        foreach (var m in p.Buttons.Values)
            if (m.Key is not null && !KeyChoice.IsKnown(m.Key.Vk)) { m.Type = ActionType.None; m.Key = null; }
        if (string.IsNullOrWhiteSpace(p.Name)) p.Name = "Perfil importado";
        return p;
    }
}
