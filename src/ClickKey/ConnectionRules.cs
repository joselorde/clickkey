// SPDX-License-Identifier: GPL-3.0-only
// Regras de ligação aos Zwift Play (secção 5 do caderno de encargos). Lógica pura e testável.
using System.Diagnostics;

namespace ClickKey;

internal readonly record struct GameSnapshot(bool ZwiftRunning, bool MyWhooshRunning);

internal enum PlayAction { None, Connect, Disconnect }

internal readonly record struct PlayDecision(PlayAction Action, bool ReleaseKeys, string Reason);

internal sealed class PlayConnectionPolicy
{
    private bool _manualConnect;
    private bool _manualRelease;
    private bool? _myWhooshWasRunning;

    /// <summary>«Ligar os Play quando o MyWhoosh abrir» (por omissão: sim).</summary>
    public bool AutoConnect { get; set; } = true;
    public bool ManualReleased => _manualRelease;
    public bool ManualConnected => _manualConnect;

    public PlayDecision Evaluate(GameSnapshot s, bool playActive)
    {
        var opened = s.MyWhooshRunning && _myWhooshWasRunning != true;
        var closed = !s.MyWhooshRunning && _myWhooshWasRunning == true;
        _myWhooshWasRunning = s.MyWhooshRunning;
        if (opened) _manualRelease = false;

        // Zwift aberto: os Play nunca são ligados; se estiverem, são desligados primeiro.
        if (s.ZwiftRunning)
        {
            _manualConnect = false;
            return new(playActive ? PlayAction.Disconnect : PlayAction.None, playActive,
                "Zwift aberto: os Play ficam ligados diretamente ao Zwift.");
        }
        // MyWhoosh fechado: desliga os Play (liberta-os para o Zwift) e solta todas as teclas.
        if (closed)
        {
            _manualConnect = false;
            return new(playActive ? PlayAction.Disconnect : PlayAction.None, true, "MyWhoosh fechado: Play libertados.");
        }
        if (_manualRelease)
            return new(playActive ? PlayAction.Disconnect : PlayAction.None, playActive, "Play libertados manualmente.");
        if (_manualConnect)
            return new(playActive ? PlayAction.None : PlayAction.Connect, false, "Ligação manual aos Play.");
        if (s.MyWhooshRunning && AutoConnect)
            return new(playActive ? PlayAction.None : PlayAction.Connect, false, "MyWhoosh aberto: a ligar os Play.");
        return new(PlayAction.None, false, s.MyWhooshRunning ? "MyWhoosh aberto; ligação automática desativada." : "À espera do jogo.");
    }

    /// <summary>Botão «Ligar Play agora». Recusado enquanto o Zwift estiver aberto.</summary>
    public bool RequestConnect(GameSnapshot s)
    {
        if (s.ZwiftRunning) return false;
        _manualConnect = true;
        _manualRelease = false;
        return true;
    }

    /// <summary>Botão «Libertar Play».</summary>
    public void RequestRelease()
    {
        _manualRelease = true;
        _manualConnect = false;
    }
}

/// <summary>Junta a política às ações reais. Chamado a cada 2 s com a lista de processos.</summary>
internal sealed class GameSupervisor(PlayConnectionPolicy policy, Func<GameSnapshot> snapshot, Func<bool> playActive,
    Action<string> connect, Action<string> disconnect, Action<string> releaseKeys)
{
    public PlayConnectionPolicy Policy { get; } = policy;
    public GameSnapshot Last { get; private set; }
    public string Reason { get; private set; } = "À espera do jogo.";

    public PlayDecision Tick()
    {
        Last = snapshot();
        var decision = Policy.Evaluate(Last, playActive());
        Reason = decision.Reason;
        // Primeiro soltam-se as teclas, depois desliga-se.
        if (decision.ReleaseKeys) releaseKeys(decision.Reason);
        if (decision.Action == PlayAction.Disconnect) disconnect(decision.Reason);
        else if (decision.Action == PlayAction.Connect) connect(decision.Reason);
        return decision;
    }
}

internal static class GameProcesses
{
    public static GameSnapshot Snapshot(IEnumerable<string> myWhooshNames)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try { names.Add(p.ProcessName); } catch { }
            finally { p.Dispose(); }
        }
        return new(ProfileDefaults.ZwiftProcesses.Any(names.Contains), myWhooshNames.Any(n => names.Contains(n.Trim())));
    }

    public static bool ZwiftRunning() =>
        ProfileDefaults.ZwiftProcesses.Any(n => { var ps = Process.GetProcessesByName(n); var any = ps.Length > 0; foreach (var p in ps) p.Dispose(); return any; });
}
