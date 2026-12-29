// SPDX-License-Identifier: GPL-3.0-only
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ClickKey;

internal sealed class SavedDevice
{
    public ulong Address { get; set; }
    public string Name { get; set; } = "";
    public DeviceKind Kind { get; set; }
    public string? Firmware { get; set; }
}

internal sealed class Settings
{
    // ---- Campos da v02 (1.x). Mantidos com os mesmos nomes para a migração e compatibilidade. ----
    public ushort PlusKey { get; set; } = 0x41;
    public ushort MinusKey { get; set; } = 0x42;
    /// <summary>«Enviar teclas apenas com o jogo em primeiro plano».</summary>
    public bool ZwiftOnly { get; set; } = true;
    public ulong? LastAddress { get; set; }
    public string LastName { get; set; } = "Zwift Click V1";
    public bool AutoReconnect { get; set; } = true;

    // ---- 2.0 ----
    public int SchemaVersion { get; set; } = 2;
    public List<SavedDevice> Devices { get; set; } = [];
    public List<Profile> Profiles { get; set; } = [];
    public string ActiveProfileId { get; set; } = ProfileDefaults.ZwiftId;
    public bool AutoProfile { get; set; } = true;
    public bool AutoConnectPlay { get; set; } = true;
    /// <summary>«Sistema», «Claro» ou «Escuro».</summary>
    public string Theme { get; set; } = "Sistema";
    public bool StartWithWindows { get; set; }
    public bool MinimizeToTray { get; set; } = true;
    /// <summary>Limiar da patilha no firmware 1.x (o BikeControl só aceita ±100).</summary>
    public int PaddleThreshold { get; set; } = 60;
    /// <summary>Limiar da patilha no firmware 2.x.</summary>
    public int PaddleThresholdFw2 { get; set; } = 25;

    private static string? _directoryOverride;
    /// <summary>%LOCALAPPDATA%\ClickKey (o mesmo da v02), salvo com --data-dir nos testes.</summary>
    public static string DirectoryPath => _directoryOverride ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClickKey");
    internal static void UseDirectory(string path) => _directoryOverride = Path.GetFullPath(path);
    public static string FilePath => Path.Combine(DirectoryPath, "settings.json");
    [JsonIgnore] public string Directory { get; private set; } = DirectoryPath;

    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static Settings Load() => Load(DirectoryPath);

    public static Settings Load(string directory)
    {
        var path = Path.Combine(directory, "settings.json");
        Settings settings;
        try
        {
            if (!File.Exists(path)) { settings = new() { Directory = directory }; settings.Normalize(); return settings; }
            var text = File.ReadAllText(path);
            bool v1;
            using (var doc = JsonDocument.Parse(text)) v1 = !doc.RootElement.TryGetProperty(nameof(SchemaVersion), out _);
            settings = JsonSerializer.Deserialize<Settings>(text, Options) ?? new();
            settings.Directory = directory;
            if (!KeyChoice.All.Any(k => k.VirtualKey == settings.PlusKey)) settings.PlusKey = 0x41;
            if (!KeyChoice.All.Any(k => k.VirtualKey == settings.MinusKey)) settings.MinusKey = 0x42;
            if (v1)
            {
                // Antes de migrar, guarda uma cópia intacta das definições da v02.
                var backup = Path.Combine(directory, "settings.v1.json.bak");
                if (!File.Exists(backup)) File.Copy(path, backup);
                settings.MigrateFromV1();
                settings.Normalize();
                settings.Save();
                AppLog.Write(LogKind.Geral, "Definições da versão 1.x migradas; cópia em settings.v1.json.bak.");
                return settings;
            }
        }
        catch (Exception ex)
        {
            AppLog.Write("Não foi possível ler as definições: " + ex.Message);
            settings = new() { Directory = directory };
        }
        settings.Normalize();
        return settings;
    }

    /// <summary>Converte as definições da v02 sem perder as teclas, o destino, o último Click e a religação.</summary>
    internal void MigrateFromV1()
    {
        SchemaVersion = 2;
        Profiles = [ProfileDefaults.Zwift(PlusKey, MinusKey), ProfileDefaults.MyWhoosh()];
        ActiveProfileId = ProfileDefaults.ZwiftId;
        AutoProfile = true;
        if (LastAddress is { } address && !Devices.Any(d => d.Address == address))
            Devices.Add(new SavedDevice { Address = address, Name = string.IsNullOrWhiteSpace(LastName) ? "Zwift Click V1" : LastName, Kind = DeviceKind.ClickV1 });
    }

    /// <summary>Garante perfis predefinidos, mapeamentos completos e valores dentro dos limites.</summary>
    internal void Normalize()
    {
        Profiles ??= [];
        Devices ??= [];
        if (!Profiles.Any(p => p.Id == ProfileDefaults.ZwiftId)) Profiles.Insert(0, ProfileDefaults.Zwift(PlusKey, MinusKey));
        if (!Profiles.Any(p => p.Id == ProfileDefaults.MyWhooshId)) Profiles.Insert(Math.Min(1, Profiles.Count), ProfileDefaults.MyWhoosh());
        foreach (var p in Profiles)
        {
            p.Buttons ??= [];
            p.Targets ??= [];
            foreach (var id in Enum.GetValues<ButtonId>())
                if (!p.Buttons.ContainsKey(id.ToString())) p.Set(id, ButtonMapping.None());
            foreach (var m in p.Buttons.Values)
            {
                if (m.Key is not null && !KeyChoice.IsKnown(m.Key.Vk)) { m.Key = null; m.Type = ActionType.None; }
                if (m.DoubleTap is not null && !KeyChoice.IsKnown(m.DoubleTap.Vk)) m.DoubleTap = null;
                if (m.LongPress is not null && !KeyChoice.IsKnown(m.LongPress.Vk)) m.LongPress = null;
            }
        }
        if (!Profiles.Any(p => p.Id == ActiveProfileId)) ActiveProfileId = ProfileDefaults.ZwiftId;
        Devices = Devices.GroupBy(d => d.Address).Select(g => g.Last()).ToList();
        PaddleThreshold = Math.Clamp(PaddleThreshold, 10, 100);
        PaddleThresholdFw2 = Math.Clamp(PaddleThresholdFw2, 5, 100);
        if (Theme is not ("Sistema" or "Claro" or "Escuro")) Theme = "Sistema";
    }

    [JsonIgnore] public Profile ZwiftProfile => Profiles.First(p => p.Id == ProfileDefaults.ZwiftId);
    [JsonIgnore] public Profile MyWhooshProfile => Profiles.First(p => p.Id == ProfileDefaults.MyWhooshId);

    public void Save()
    {
        // Mantém PlusKey/MinusKey iguais ao perfil Zwift, como a v02 os lê.
        var zwift = Profiles.FirstOrDefault(p => p.Id == ProfileDefaults.ZwiftId);
        if (zwift is not null)
        {
            if (zwift.Get(ButtonId.C_Plus) is { Type: ActionType.Tap, Key: { Ctrl: false, Shift: false, Alt: false } plus }) PlusKey = plus.Vk;
            if (zwift.Get(ButtonId.C_Minus) is { Type: ActionType.Tap, Key: { Ctrl: false, Shift: false, Alt: false } minus }) MinusKey = minus.Vk;
        }
        System.IO.Directory.CreateDirectory(Directory);
        var file = Path.Combine(Directory, "settings.json");
        var temp = file + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(this, Options));
        File.Move(temp, file, true);
    }
}

internal enum LogKind { Geral, Ligacao, Pacote, Botao, Tecla }

internal sealed record LogEntry(DateTimeOffset Time, LogKind Kind, string Message)
{
    public string KindName => Kind switch
    {
        LogKind.Ligacao => "Ligação", LogKind.Pacote => "Pacote", LogKind.Botao => "Botão", LogKind.Tecla => "Tecla", _ => "Geral",
    };
    public override string ToString() => $"{Time:HH:mm:ss.fff}  {KindName,-8} {Message}";
}

/// <summary>
/// Registo local de diagnóstico. Guarda ligações, pacotes recebidos dos comandos, botões e teclas
/// enviadas pelo ClickKey. Nunca regista o que o utilizador escreve no teclado.
/// </summary>
internal static class AppLog
{
    private static readonly object Sync = new();
    public static bool Persist { get; set; } = true;
    public static event Action<LogEntry>? Entry;
    public static string FilePath => Path.Combine(Settings.DirectoryPath, "diagnostico.log");

    public static void Write(string message) => Write(LogKind.Geral, message);

    public static void Write(LogKind kind, string message)
    {
        var entry = new LogEntry(DateTimeOffset.Now, kind, message);
        try { Entry?.Invoke(entry); } catch { }
        if (!Persist) return;
        lock (Sync)
        {
            try
            {
                System.IO.Directory.CreateDirectory(Settings.DirectoryPath);
                var path = FilePath;
                if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Move(path, path + ".anterior", true);
                File.AppendAllText(path, $"{entry.Time:O} [{entry.KindName}] {message}{Environment.NewLine}");
            }
            catch { }
        }
    }
}
