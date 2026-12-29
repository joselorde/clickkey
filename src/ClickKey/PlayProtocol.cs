// SPDX-License-Identifier: GPL-3.0-only
// Leitura das mensagens dos Zwift Play (firmware 1.x e 2.x). Implementação C# nova.
// Disposição das mensagens adaptada do BikeControl, tag gpl3 (GPL-3.0, Jonas Bark e
// colaboradores): zwift_play.dart (PlayKeyPadStatus) e zwift_ride.dart (RideKeyPadStatus,
// máscaras RideButtonMask). Ver ATRIBUICOES.txt.
namespace ClickKey;

internal enum ZwiftMessage { Empty, Handshake, KeepAlive, Battery, Click, Play, Ride, Unknown }

/// <summary>Posição analógica de uma patilha. <see cref="Right"/> indica o comando direito.</summary>
internal readonly record struct PaddleReading(bool Right, int Value);

internal sealed record PlayReport(ButtonSet Digital, PaddleReading[] Paddles, string Format);

internal static class PlayProtocol
{
    public static readonly Guid ServiceFw2 = new("0000fc82-0000-1000-8000-00805f9b34fb");
    public const byte TypePlay = 0x07, TypeRide = 0x23, TypeKeepAlive = 0x15, TypeBattery = 0x19, TypeClick = 0x37;

    public static ZwiftMessage Classify(ReadOnlySpan<byte> packet)
    {
        if (packet.IsEmpty) return ZwiftMessage.Empty;
        // Resposta à saudação: «RideOn» seguido de 01 03 (Click), 01 04 (Play) ou 02 03 (Click V2).
        if (packet.StartsWith(ClickProtocol.Start)) return ZwiftMessage.Handshake;
        return packet[0] switch
        {
            TypeKeepAlive => ZwiftMessage.KeepAlive,
            TypeBattery => ZwiftMessage.Battery,
            TypeClick => ZwiftMessage.Click,
            TypePlay => ZwiftMessage.Play,
            TypeRide => ZwiftMessage.Ride,
            _ => ZwiftMessage.Unknown,
        };
    }

    /// <summary>Tipo 0x19: <c>mensagem[1]</c>, depois do byte de tipo, é a percentagem.</summary>
    public static bool TryParseBattery(ReadOnlySpan<byte> packet, out int percent)
    {
        percent = 0;
        if (packet.Length < 3 || packet[0] != TypeBattery || packet[2] > 100) return false;
        percent = packet[2];
        return true;
    }

    /// <summary>
    /// Firmware 1.x, tipo 0x07 = PlayKeyPadStatus. Enum ON = 0 (premido), OFF = 1 (solto);
    /// um campo omitido vale ON, como no Click V1. Campos desconhecidos são rejeitados.
    /// </summary>
    public static bool TryParsePlay(ReadOnlySpan<byte> packet, out PlayReport report)
    {
        report = null!;
        if (packet.Length is < 1 or > 256 || packet[0] != TypePlay) return false;
        var reader = new ProtoReader(packet[1..]);
        Span<bool> pressed = stackalloc bool[8]; // índices 1..7
        pressed.Fill(true);
        var analog = 0;
        while (!reader.End)
        {
            if (!reader.Tag(out var field, out var wire)) return false;
            switch (field)
            {
                case >= 1 and <= 7:
                    if (wire != 0 || !reader.Varint(out var value) || value > 1) return false;
                    pressed[field] = value == 0;
                    break;
                case 8:
                    if (wire != 0 || !reader.Varint(out var lr) || !TryZigZag32(lr, out analog)) return false;
                    break;
                case 9:
                    if (wire != 0 || !reader.Varint(out var ud) || !TryZigZag32(ud, out _)) return false;
                    break;
                default:
                    return false;
            }
        }
        var right = pressed[1]; // RightPad: ON(0) = comando direito
        var digital = ButtonSet.Empty;
        ReadOnlySpan<ButtonId> map = right
            ? [ButtonId.R_Y, ButtonId.R_Z, ButtonId.R_A, ButtonId.R_B, ButtonId.R_Side, ButtonId.R_On]
            : [ButtonId.L_Up, ButtonId.L_Left, ButtonId.L_Right, ButtonId.L_Down, ButtonId.L_Side, ButtonId.L_On];
        for (var i = 0; i < map.Length; i++) if (pressed[i + 2]) digital = digital.With(map[i]);
        report = new(digital, [new PaddleReading(right, analog)], "Play 1.x / 0x07");
        return true;
    }

    // Firmware 2.x: máscara de bits RideKeyPadStatus.ButtonMap; bit a 0 = premido.
    private static readonly (uint Mask, ButtonId Button)[] RideBits =
    [
        (0x00001, ButtonId.L_Left), (0x00002, ButtonId.L_Up), (0x00004, ButtonId.L_Right), (0x00008, ButtonId.L_Down),
        (0x00010, ButtonId.R_A), (0x00020, ButtonId.R_B), (0x00040, ButtonId.R_Y), (0x00080, ButtonId.R_Z),
        // Nos Play 2.x o botão lateral aparece como «shift up» esquerdo/direito.
        (0x00100, ButtonId.L_Side), (0x01000, ButtonId.R_Side),
        (0x00800, ButtonId.L_On), (0x08000, ButtonId.R_On),
        // 0x00200/0x02000 (shift down) e 0x00400/0x04000 (power-up) só existem no Zwift Ride: ignorados.
    ];

    /// <summary>
    /// Firmware 2.x, tipo 0x23 = RideKeyPadStatus: campo 1 ButtonMap (uint32), campo 3 repetido
    /// RideAnalogKeyPress (1 = Location: 0 esquerda, 1 direita; 2 = AnalogValue em zigzag).
    /// Aceita também o grupo do campo 2 (RideAnalogKeyGroup) de definições mais antigas.
    /// Sem ButtonMap a mensagem é rejeitada: em proto3 isso significaria «tudo premido».
    /// </summary>
    public static bool TryParseRide(ReadOnlySpan<byte> packet, out PlayReport report)
    {
        report = null!;
        if (packet.Length is < 2 or > 512 || packet[0] != TypeRide) return false;
        var reader = new ProtoReader(packet[1..]);
        ulong? map = null;
        var paddles = new List<PaddleReading>(2);
        while (!reader.End)
        {
            if (!reader.Tag(out var field, out var wire)) return false;
            switch (field)
            {
                case 1:
                    if (wire != 0 || !reader.Varint(out var bits) || bits > uint.MaxValue) return false;
                    map = bits;
                    break;
                case 3:
                    if (wire != 2 || !reader.Bytes(out var press) || !TryAnalog(press, paddles)) return false;
                    break;
                case 2:
                    if (wire != 2 || !reader.Bytes(out var group)) return false;
                    var g = new ProtoReader(group);
                    while (!g.End)
                    {
                        if (!g.Tag(out var gf, out var gw)) return false;
                        if (gf == 1) { if (gw != 2 || !g.Bytes(out var inner) || !TryAnalog(inner, paddles)) return false; }
                        else if (!g.Skip(gw)) return false;
                    }
                    break;
                default:
                    if (!reader.Skip(wire)) return false;
                    break;
            }
        }
        if (map is null) return false;
        var digital = ButtonSet.Empty;
        foreach (var (mask, button) in RideBits) if ((map.Value & mask) == 0) digital = digital.With(button);
        // Uma patilha que não vem na mensagem está em repouso: cada 0x23 é um estado completo.
        var left = paddles.Where(p => !p.Right).Select(p => p.Value).DefaultIfEmpty(0).Last();
        var right = paddles.Where(p => p.Right).Select(p => p.Value).DefaultIfEmpty(0).Last();
        report = new(digital, [new PaddleReading(false, left), new PaddleReading(true, right)], "Play 2.x / 0x23");
        return true;
    }

    private static bool TryAnalog(ReadOnlySpan<byte> data, List<PaddleReading> paddles)
    {
        var reader = new ProtoReader(data);
        ulong location = 0;
        var value = 0;
        while (!reader.End)
        {
            if (!reader.Tag(out var field, out var wire)) return false;
            if (field == 1) { if (wire != 0 || !reader.Varint(out location) || location > 3) return false; }
            else if (field == 2) { if (wire != 0 || !reader.Varint(out var raw) || !TryZigZag32(raw, out value)) return false; }
            else if (!reader.Skip(wire)) return false;
        }
        // 0 = patilha esquerda, 1 = patilha direita; 2 e 3 não são usados nos Play.
        if (location <= 1) paddles.Add(new PaddleReading(location == 1, value));
        return true;
    }

    public static bool TryZigZag32(ulong encoded, out int value)
    {
        value = 0;
        if (encoded > uint.MaxValue) return false;
        var u = (uint)encoded;
        value = (int)(u >> 1) ^ -(int)(u & 1);
        return true;
    }

    /// <summary>
    /// Direção da patilha: no comando direito, valor &lt; 0 = para dentro e &gt; 0 = para fora;
    /// no esquerdo é o contrário. [CONFIRMAR] em hardware.
    /// </summary>
    public static ButtonId PaddleButton(bool right, int value)
    {
        var inward = right ? value < 0 : value > 0;
        return right
            ? inward ? ButtonId.R_PaddleIn : ButtonId.R_PaddleOut
            : inward ? ButtonId.L_PaddleIn : ButtonId.L_PaddleOut;
    }
}

/// <summary>
/// Converte as posições analógicas em botões, com limiar configurável e uma pequena histerese
/// (solta abaixo de 3/4 do limiar) para a patilha não «tremer» perto do limiar.
/// </summary>
internal sealed class PaddleResolver
{
    private readonly ButtonId?[] _active = new ButtonId?[2]; // 0 = esquerda, 1 = direita
    public int LastLeft { get; private set; }
    public int LastRight { get; private set; }

    public ButtonSet Resolve(IEnumerable<PaddleReading> readings, int threshold)
    {
        threshold = Math.Clamp(threshold, 1, 100);
        var release = Math.Max(1, threshold * 3 / 4);
        foreach (var reading in readings)
        {
            var side = reading.Right ? 1 : 0;
            if (reading.Right) LastRight = reading.Value; else LastLeft = reading.Value;
            var magnitude = Math.Abs((long)reading.Value);
            var current = _active[side];
            if (magnitude >= threshold) _active[side] = PlayProtocol.PaddleButton(reading.Right, reading.Value);
            else if (current is not null && magnitude >= release && reading.Value != 0 &&
                     PlayProtocol.PaddleButton(reading.Right, reading.Value) == current) { /* mantém */ }
            else _active[side] = null;
        }
        var set = ButtonSet.Empty;
        foreach (var b in _active) if (b is { } id) set = set.With(id);
        return set;
    }

    public void Reset() { _active[0] = _active[1] = null; LastLeft = LastRight = 0; }
}

/// <summary>Leitor protobuf mínimo e estrito (sem exceções).</summary>
internal ref struct ProtoReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _offset;
    public ProtoReader(ReadOnlySpan<byte> data) { _data = data; _offset = 0; }
    public readonly bool End => _offset >= _data.Length;

    public bool Varint(out ulong value)
    {
        value = 0;
        for (var i = 0; i < 10 && _offset < _data.Length; i++)
        {
            var b = _data[_offset++];
            if (i == 9 && b > 1) return false;
            value |= (ulong)(b & 127) << (7 * i);
            if ((b & 128) == 0) return true;
        }
        return false;
    }

    public bool Tag(out int field, out int wire)
    {
        field = wire = 0;
        if (!Varint(out var tag) || tag >> 3 == 0 || tag >> 3 > 536_870_911) return false;
        field = (int)(tag >> 3);
        wire = (int)(tag & 7);
        return true;
    }

    public bool Bytes(out ReadOnlySpan<byte> data)
    {
        data = default;
        if (!Varint(out var length) || length > (ulong)(_data.Length - _offset)) return false;
        data = _data.Slice(_offset, (int)length);
        _offset += (int)length;
        return true;
    }

    public bool Skip(int wire)
    {
        switch (wire)
        {
            case 0: return Varint(out _);
            case 1: if (_data.Length - _offset < 8) return false; _offset += 8; return true;
            case 2: return Bytes(out _);
            case 5: if (_data.Length - _offset < 4) return false; _offset += 4; return true;
            default: return false;
        }
    }
}
