// SPDX-License-Identifier: GPL-3.0-only
// Click V1 protocol adapted from BikeControl, tag gpl3 (Jonas Bark and contributors).
// New C# implementation and stricter packet validation: 2026-11-08.
namespace ClickKey;

internal readonly record struct ButtonState(bool Plus, bool Minus);

internal static class ClickProtocol
{
    public static readonly Guid Service = new("00000001-19ca-4651-86e5-fa29dcdd09d1");
    public static readonly Guid Notify = new("00000002-19ca-4651-86e5-fa29dcdd09d1");
    public static readonly Guid Write = new("00000003-19ca-4651-86e5-fa29dcdd09d1");
    public static readonly Guid Indicate = new("00000004-19ca-4651-86e5-fa29dcdd09d1");
    public static readonly byte[] Start = "RideOn"u8.ToArray();

    // The Click sends type 0x37 followed by protobuf enum fields:
    // 1 = plus, 2 = minus; ON=0, OFF=1. Omitted fields default to ON.
    public static bool TryParse(ReadOnlySpan<byte> packet, out ButtonState state)
    {
        state = default;
        if (packet.IsEmpty || packet[0] != 0x37) return false;
        var plus = true;
        var minus = true;
        var offset = 1;
        while (offset < packet.Length)
        {
            if (!ReadVarint(packet, ref offset, out var tag) || tag >> 3 == 0) return false;
            var field = tag >> 3;
            var wire = tag & 7;
            if (field is 1 or 2)
            {
                if (wire != 0 || !ReadVarint(packet, ref offset, out var value) || value > 1) return false;
                if (field == 1) plus = value == 0; else minus = value == 0;
            }
            else
            {
                switch (wire)
                {
                    case 0: if (!ReadVarint(packet, ref offset, out _)) return false; break;
                    case 1: if (packet.Length - offset < 8) return false; offset += 8; break;
                    case 2:
                        if (!ReadVarint(packet, ref offset, out var length) || length > (ulong)(packet.Length - offset)) return false;
                        offset += (int)length;
                        break;
                    case 5: if (packet.Length - offset < 4) return false; offset += 4; break;
                    default: return false;
                }
            }
        }
        state = new(plus, minus);
        return true;
    }

    private static bool ReadVarint(ReadOnlySpan<byte> data, ref int offset, out ulong value)
    {
        value = 0;
        for (var i = 0; i < 10 && offset < data.Length; i++)
        {
            var b = data[offset++];
            if (i == 9 && b > 1) return false;
            value |= (ulong)(b & 127) << (7 * i);
            if ((b & 128) == 0) return true;
        }
        return false;
    }
}

internal sealed class PressTracker
{
    private ButtonState _previous;
    public ButtonState Update(ButtonState current)
    {
        var edges = new ButtonState(current.Plus && !_previous.Plus, current.Minus && !_previous.Minus);
        _previous = current;
        return edges;
    }
    public void Reset() => _previous = default;
}
