// SPDX-License-Identifier: GPL-3.0-only
// Motor de ações: transforma premir/soltar de botões físicos em teclas.
// Regra da pressão longa (550 ms) inspirada em base_device.dart do BikeControl, tag gpl3.
namespace ClickKey;

/// <summary>Saída de teclado. A implementação real usa SendInput; os testes usam uma falsa.</summary>
internal interface IKeySink
{
    /// <summary>Tecla em baixo. Devolve null se foi enviada; caso contrário, o motivo.</summary>
    string? Down(ushort vk, Profile profile);
    /// <summary>Tecla em cima. Tem de ser sempre enviada.</summary>
    void Up(ushort vk);
    /// <summary>Toque: em baixo, 65 ms, em cima.</summary>
    void Tap(KeyStroke stroke, Profile profile, string label);
}

/// <summary>Relógio com temporizadores. Na app usa o Dispatcher; nos testes é simulado.</summary>
internal interface IEngineClock
{
    long NowMs { get; }
    IDisposable After(int milliseconds, Action action);
}

internal sealed class ActionEngine
{
    public const int TapMs = 65, DoubleTapMs = 300, LongPressMs = 550, HoldLimitMs = 30_000;

    private sealed class Press
    {
        public long DownAt;
        public ButtonMapping Mapping = ButtonMapping.None();
        public bool Consumed;
        public KeyStroke? Held;
        public IDisposable? LongTimer;
        public IDisposable? LimitTimer;
        public void StopTimers() { LongTimer?.Dispose(); LimitTimer?.Dispose(); LongTimer = LimitTimer = null; }
    }

    private sealed record Pending(ButtonMapping Mapping, IDisposable Timer);

    private readonly IKeySink _sink;
    private readonly IEngineClock _clock;
    private readonly Dictionary<ushort, int> _held = [];
    private readonly Dictionary<(string Source, ButtonId Button), Press> _presses = [];
    private readonly Dictionary<(string Source, ButtonId Button), Pending> _pending = [];

    public ActionEngine(IKeySink sink, IEngineClock clock) { _sink = sink; _clock = clock; }

    public Profile? Profile { get; private set; }
    public bool Paused { get; private set; }
    public bool Enabled { get; private set; } = true;
    public IReadOnlyCollection<ushort> HeldKeys => _held.Keys;
    public int HeldCount(ushort vk) => _held.TryGetValue(vk, out var c) ? c : 0;
    public event Action<string>? Log;

    // ---------- Eventos que obrigam a soltar tudo (secção 6.3) ----------

    /// <summary>Muda o perfil. Se for outro perfil, solta todas as teclas.</summary>
    public void SetProfile(Profile? profile)
    {
        if (ReferenceEquals(profile, Profile)) return;
        var changed = profile?.Id != Profile?.Id;
        if (changed && Profile is not null) ReleaseAll("o perfil mudou");
        Profile = profile;
    }

    public void SetPaused(bool paused)
    {
        if (paused) ReleaseAll("envio pausado");
        Paused = paused;
    }

    /// <summary>A janela ativa deixou (ou não) de ser o destino.</summary>
    public void ForegroundChanged(bool isTarget)
    {
        if (!isTarget) ReleaseAll("a janela ativa deixou de ser o destino");
    }

    /// <summary>Um comando desligou-se: solta as teclas que ele mantinha.</summary>
    public void DeviceDisconnected(string source)
    {
        var any = false;
        foreach (var key in _presses.Keys.Where(k => k.Source == source).ToArray())
        {
            var press = _presses[key];
            press.StopTimers();
            if (press.Held is { } stroke) { Release(stroke); any = true; }
            _presses.Remove(key);
        }
        foreach (var key in _pending.Keys.Where(k => k.Source == source).ToArray())
        {
            _pending[key].Timer.Dispose();
            _pending.Remove(key);
        }
        if (any) Log?.Invoke("Teclas soltas: o comando desligou-se.");
    }

    /// <summary>A aplicação vai fechar (incluindo exceção não tratada).</summary>
    public void Shutdown()
    {
        ReleaseAll("a aplicação vai fechar");
        Enabled = false;
    }

    /// <summary>Solta todas as teclas em baixo e cancela ações pendentes, sem gerar novas teclas.</summary>
    public void ReleaseAll(string reason)
    {
        foreach (var p in _pending.Values) p.Timer.Dispose();
        _pending.Clear();
        foreach (var press in _presses.Values)
        {
            press.StopTimers();
            press.Held = null;
            press.Consumed = true; // o soltar físico posterior já não faz nada
        }
        if (_held.Count == 0) return;
        // Tecla principal primeiro, modificadores no fim.
        foreach (var vk in _held.Keys.OrderBy(IsModifier).ToArray()) _sink.Up(vk);
        _held.Clear();
        Log?.Invoke("Teclas soltas: " + reason + ".");
    }

    private static bool IsModifier(ushort vk) => vk is KeyStroke.VkCtrl or KeyStroke.VkShift or KeyStroke.VkAlt;

    // ---------- Botões ----------

    public void ButtonDown(string source, ButtonId id)
    {
        var key = (source, id);
        if (_presses.ContainsKey(key)) return; // repetição
        var press = new Press { DownAt = _clock.NowMs };
        _presses[key] = press;
        if (!Enabled || Paused || Profile is null) { press.Consumed = true; return; }
        var mapping = Profile.Get(id);
        press.Mapping = mapping;
        if (!mapping.IsActive) { press.Consumed = true; return; }

        if (mapping.Type == ActionType.Hold)
        {
            press.Consumed = true;
            if (Acquire(mapping.Key!))
            {
                press.Held = mapping.Key;
                press.LimitTimer = _clock.After(HoldLimitMs, () => HoldExpired(key));
            }
            return;
        }

        // Toque. Segunda pressão dentro da janela do duplo toque?
        if (_pending.Remove(key, out var pending))
        {
            pending.Timer.Dispose();
            press.Consumed = true;
            Fire(pending.Mapping.DoubleTap!, id, "duplo toque");
            return;
        }
        var hasLong = mapping.LongPress is not null;
        var hasDouble = mapping.DoubleTap is not null;
        if (!hasLong && !hasDouble)
        {
            press.Consumed = true;
            Fire(mapping.Key!, id, "toque");
            return;
        }
        if (hasLong) press.LongTimer = _clock.After(LongPressMs, () => LongPressFired(key));
        else
        {
            // Só duplo toque: o toque simples espera pelo fim da janela de 300 ms.
            press.Consumed = true;
            StartPending(key, mapping, press.DownAt);
        }
    }

    public void ButtonUp(string source, ButtonId id)
    {
        var key = (source, id);
        if (!_presses.Remove(key, out var press)) return;
        press.StopTimers();
        if (press.Held is { } stroke) Release(stroke);
        if (press.Consumed || !Enabled || Paused) return;
        // Toque com pressão longa, solto antes dos 550 ms.
        if (press.Mapping.DoubleTap is not null) StartPending(key, press.Mapping, press.DownAt);
        else Fire(press.Mapping.Key!, id, "toque");
    }

    private void StartPending((string Source, ButtonId Button) key, ButtonMapping mapping, long firstDownAt)
    {
        var remaining = DoubleTapMs - (int)(_clock.NowMs - firstDownAt);
        if (remaining <= 0) { Fire(mapping.Key!, key.Button, "toque"); return; }
        IDisposable? timer = null;
        timer = _clock.After(remaining, () =>
        {
            if (_pending.TryGetValue(key, out var p) && ReferenceEquals(p.Timer, timer))
            {
                _pending.Remove(key);
                Fire(mapping.Key!, key.Button, "toque");
            }
        });
        _pending[key] = new Pending(mapping, timer);
    }

    private void LongPressFired((string Source, ButtonId Button) key)
    {
        if (!_presses.TryGetValue(key, out var press) || press.Consumed) return;
        press.Consumed = true;
        press.LongTimer = null;
        Fire(press.Mapping.LongPress!, key.Button, "pressão longa");
    }

    private void HoldExpired((string Source, ButtonId Button) key)
    {
        if (!_presses.TryGetValue(key, out var press) || press.Held is null) return;
        var stroke = press.Held;
        press.Held = null;
        press.LimitTimer = null;
        Release(stroke);
        Log?.Invoke($"Segurança: {ButtonInfo.Title(key.Button)} esteve premido mais de {HoldLimitMs / 1000} s; a tecla {stroke} foi solta.");
    }

    private void Fire(KeyStroke stroke, ButtonId id, string kind)
    {
        if (!Enabled || Paused || Profile is null) return;
        // Não interfere com uma tecla que está a ser mantida por outro botão.
        if (stroke.Sequence().Any(_held.ContainsKey))
        {
            Log?.Invoke($"{ButtonInfo.Title(id)}: {stroke} já está premida por outro botão; toque ignorado.");
            return;
        }
        _sink.Tap(stroke, Profile, $"{ButtonInfo.Title(id)} ({kind})");
    }

    /// <summary>Contagem de referências: a tecla só desce na primeira referência e só sobe na última.</summary>
    private bool Acquire(KeyStroke stroke)
    {
        var acquired = new List<ushort>(4);
        foreach (var vk in stroke.Sequence())
        {
            if (_held.TryGetValue(vk, out var count)) { _held[vk] = count + 1; acquired.Add(vk); continue; }
            var error = _sink.Down(vk, Profile!);
            if (error is not null)
            {
                Log?.Invoke($"{stroke}: {error}");
                for (var i = acquired.Count - 1; i >= 0; i--) Decrement(acquired[i]);
                return false;
            }
            _held[vk] = 1;
            acquired.Add(vk);
        }
        return true;
    }

    private void Release(KeyStroke stroke)
    {
        var sequence = stroke.Sequence();
        for (var i = sequence.Length - 1; i >= 0; i--) Decrement(sequence[i]);
    }

    private void Decrement(ushort vk)
    {
        if (!_held.TryGetValue(vk, out var count)) return;
        if (count <= 1) { _held.Remove(vk); _sink.Up(vk); }
        else _held[vk] = count - 1;
    }
}

/// <summary>Relógio simulado para os testes.</summary>
internal sealed class ManualClock : IEngineClock
{
    private sealed class Entry(long due, long order, Action action) : IDisposable
    {
        public readonly long Due = due, Order = order;
        public readonly Action Action = action;
        public bool Cancelled;
        public void Dispose() => Cancelled = true;
    }
    private readonly List<Entry> _entries = [];
    private long _order;
    public long NowMs { get; private set; }
    public IDisposable After(int milliseconds, Action action)
    {
        var e = new Entry(NowMs + Math.Max(0, milliseconds), _order++, action);
        _entries.Add(e);
        return e;
    }
    public void Advance(int milliseconds)
    {
        var target = NowMs + milliseconds;
        while (true)
        {
            var next = _entries.Where(e => !e.Cancelled && e.Due <= target).OrderBy(e => e.Due).ThenBy(e => e.Order).FirstOrDefault();
            if (next is null) break;
            _entries.Remove(next);
            NowMs = next.Due;
            next.Action();
        }
        _entries.RemoveAll(e => e.Cancelled);
        NowMs = target;
    }
}
