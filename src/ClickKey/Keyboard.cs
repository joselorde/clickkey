// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ClickKey;

internal sealed record KeyChoice(string Label, ushort VirtualKey)
{
    public override string ToString() => Label;
    public static readonly KeyChoice[] All = Build();
    private static KeyChoice[] Build()
    {
        var list = new List<KeyChoice>();
        for (var c = 'A'; c <= 'Z'; c++) list.Add(new(c.ToString(), c));
        for (var c = '0'; c <= '9'; c++) list.Add(new(c.ToString(), c));
        list.AddRange([new("Espaço", 0x20), new("Enter", 0x0d), new("Esc", 0x1b), new("Tab", 0x09),
            new("Seta esquerda", 0x25), new("Seta cima", 0x26), new("Seta direita", 0x27), new("Seta baixo", 0x28)]);
        for (var i = 1; i <= 12; i++) list.Add(new("F" + i, (ushort)(0x6f + i)));
        // Acrescentadas na 2.0.
        list.AddRange([new("Page Up", 0x21), new("Page Down", 0x22), new("Home", 0x24), new("End", 0x23)]);
        for (var i = 0; i <= 9; i++) list.Add(new("Num " + i, (ushort)(0x60 + i)));
        list.AddRange([new("Num +", 0x6b), new("Num −", 0x6d), new("Num ×", 0x6a), new("Num ÷", 0x6f), new("Num ,", 0x6e),
            new("-", 0xbd), new("+", 0xbb), new(",", 0xbc), new(".", 0xbe)]);
        return list.ToArray();
    }
    public static string NameOf(ushort vk) => All.FirstOrDefault(k => k.VirtualKey == vk)?.Label ?? $"VK 0x{vk:X2}";
    public static bool IsKnown(ushort vk) => All.Any(k => k.VirtualKey == vk);
}

/// <summary>Uma tecla com Ctrl/Shift/Alt opcionais.</summary>
internal sealed record KeyStroke(ushort Vk, bool Ctrl = false, bool Shift = false, bool Alt = false)
{
    public const ushort VkShift = 0x10, VkCtrl = 0x11, VkAlt = 0x12;
    /// <summary>Teclas pela ordem de premir: modificadores primeiro, tecla no fim.</summary>
    public ushort[] Sequence()
    {
        var keys = new List<ushort>(4);
        if (Ctrl) keys.Add(VkCtrl);
        if (Shift) keys.Add(VkShift);
        if (Alt) keys.Add(VkAlt);
        keys.Add(Vk);
        return keys.ToArray();
    }
    public override string ToString() =>
        (Ctrl ? "Ctrl+" : "") + (Shift ? "Shift+" : "") + (Alt ? "Alt+" : "") + KeyChoice.NameOf(Vk);
    /// <summary>Texto curto para o distintivo do botão desenhado.</summary>
    public string Short() => ToString().Replace("Seta esquerda", "←").Replace("Seta cima", "↑").Replace("Seta direita", "→").Replace("Seta baixo", "↓");
}

internal static class Keyboard
{
    [StructLayout(LayoutKind.Sequential)] internal struct Input { public uint Type; public InputUnion Union; }
    [StructLayout(LayoutKind.Explicit)] internal struct InputUnion
    {
        [FieldOffset(0)] public KeyboardInput Keyboard;
        [FieldOffset(0)] public MouseInput Mouse;
    }
    [StructLayout(LayoutKind.Sequential)] internal struct KeyboardInput
    { public ushort Vk, Scan; public uint Flags, Time; public UIntPtr Extra; }
    [StructLayout(LayoutKind.Sequential)] internal struct MouseInput
    { public int X, Y; public uint Data, Flags, Time; public UIntPtr Extra; }
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, Input[] inputs, int size);
    [DllImport("user32.dll")] private static extern uint MapVirtualKeyEx(uint code, uint type, IntPtr layout);
    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint threadId);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);

    public static bool IsZwift(string processName) => processName.Equals("ZwiftApp", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("Zwift", StringComparison.OrdinalIgnoreCase);

    internal static bool IsForegroundWindow(IntPtr window) => GetForegroundWindow() == window;
    internal static IntPtr ForegroundWindow() => GetForegroundWindow();
    internal static bool IsKeyDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    public static string ForegroundProcess()
    {
        try
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
            using var process = Process.GetProcessById((int)pid);
            return process.ProcessName;
        }
        catch { return ""; }
    }

    // Teclas que precisam do prefixo E0 (estendidas) mesmo quando o esquema de teclado não o indica:
    // setas, Page Up/Down, Home/End, Insert/Delete e Num ÷.
    private static bool ForceExtended(ushort vk) => vk is >= 0x21 and <= 0x28 or 0x2d or 0x2e or 0x6f;

    internal static Input MakeInput(ushort vk, bool up, IntPtr layout)
    {
        var mapped = MapVirtualKeyEx(vk, 4 /* MAPVK_VK_TO_VSC_EX */, layout);
        if (mapped == 0) throw new InvalidOperationException("Esta tecla não tem código físico no teclado ativo.");
        // Some layouts omit the E0 prefix for these virtual keys even with mapping mode 4.
        var extended = (mapped & 0xff00) != 0 || ForceExtended(vk);
        return new Input { Type = 1, Union = new InputUnion { Keyboard = new KeyboardInput {
            Scan = (ushort)(mapped & 0xff), Flags = 0x0008u | (up ? 0x0002u : 0) | (extended ? 0x0001u : 0) } } };
    }

    private static readonly int[] Modifiers = [0x10, 0x11, 0x12, 0x5b, 0x5c];

    /// <summary>Verdadeiro se uma tecla física ou modificador estiver premido (exceto as que o próprio ClickKey mantém).</summary>
    internal static bool PhysicalKeyHeld(IEnumerable<ushort> keys, IReadOnlyCollection<ushort>? ownHeld)
    {
        foreach (var k in Modifiers.Concat(keys.Select(k => (int)k)).Distinct())
        {
            if (ownHeld is not null && ownHeld.Contains((ushort)k)) continue;
            if (IsKeyDown(k)) return true;
        }
        return false;
    }

    /// <summary>Comportamento da v02, mantido para o modo Zwift e para o --input-test.</summary>
    public static Task<string> TapAsync(ushort vk, bool zwiftOnly, IntPtr expectedWindow = default) =>
        TapAsync(new KeyStroke(vk), zwiftOnly ? IsZwift : null, "Zwift", expectedWindow, null);

    /// <summary>Toque: tecla em baixo, espera 65 ms, tecla em cima.</summary>
    public static async Task<string> TapAsync(KeyStroke stroke, Func<string, bool>? isTarget, string targetName,
        IntPtr expectedWindow = default, IReadOnlyCollection<ushort>? ownHeld = null)
    {
        var hwnd = GetForegroundWindow();
        if (expectedWindow != IntPtr.Zero && hwnd != expectedWindow) return "A janela de teste perdeu o foco.";
        var thread = GetWindowThreadProcessId(hwnd, out _);
        if (isTarget is not null && !isTarget(ForegroundProcess())) return "Recebido; coloca a janela do " + targetName + " em primeiro plano.";
        // Avoid accidental shortcuts and interfering with a physical key being held.
        if (PhysicalKeyHeld([stroke.Vk], ownHeld))
            return "Recebido; tecla física ou modificador premido. Envio ignorado.";
        var layout = GetKeyboardLayout(thread);
        var sequence = stroke.Sequence();
        var downs = sequence.Select(k => MakeInput(k, false, layout)).ToArray();
        var ups = sequence.Reverse().Select(k => MakeInput(k, true, layout)).ToArray();
        if (GetForegroundWindow() != hwnd) return "A janela ativa mudou; envio ignorado.";
        try
        {
            if (SendInput((uint)downs.Length, downs, Marshal.SizeOf<Input>()) != downs.Length)
                throw new InvalidOperationException("O Windows bloqueou o envio da tecla. Verifica se o jogo está a correr como administrador.");
            await Task.Delay(65);
        }
        finally
        {
            // Release even when focus changed or an error occurred after key-down.
            if (SendInput((uint)ups.Length, ups, Marshal.SizeOf<Input>()) != ups.Length)
                AppLog.Write("O Windows não confirmou a libertação da tecla " + stroke);
        }
        return "Tecla enviada à janela ativa.";
    }

    /// <summary>Tecla em baixo (manter premido). Devolve null se foi enviada, ou o motivo de não ter sido.</summary>
    public static string? KeyDown(ushort vk, Func<string, bool>? isTarget, string targetName, IReadOnlyCollection<ushort>? ownHeld)
    {
        var hwnd = GetForegroundWindow();
        var thread = GetWindowThreadProcessId(hwnd, out _);
        if (isTarget is not null && !isTarget(ForegroundProcess())) return "Recebido; coloca a janela do " + targetName + " em primeiro plano.";
        if (PhysicalKeyHeld([vk], ownHeld)) return "Recebido; tecla física ou modificador premido. Envio ignorado.";
        var input = MakeInput(vk, false, GetKeyboardLayout(thread));
        if (GetForegroundWindow() != hwnd) return "A janela ativa mudou; envio ignorado.";
        if (SendInput(1, [input], Marshal.SizeOf<Input>()) != 1)
            return "O Windows bloqueou o envio da tecla. Verifica se o jogo está a correr como administrador.";
        return null;
    }

    /// <summary>Tecla em cima. É sempre enviada, mesmo que a janela ativa tenha mudado.</summary>
    public static bool KeyUp(ushort vk)
    {
        try
        {
            var input = MakeInput(vk, true, GetKeyboardLayout(GetWindowThreadProcessId(GetForegroundWindow(), out _)));
            return SendInput(1, [input], Marshal.SizeOf<Input>()) == 1;
        }
        catch (Exception ex) { AppLog.Write("Libertação da tecla " + vk + ": " + ex.Message); return false; }
    }
}
