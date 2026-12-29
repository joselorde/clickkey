// SPDX-License-Identifier: GPL-3.0-only
using System.Diagnostics;
using System.Windows.Threading;

namespace ClickKey;

/// <summary>Saída real: SendInput com scancodes, só para o processo de destino do perfil.</summary>
internal sealed class KeyboardSink : IKeySink
{
    private readonly HashSet<ushort> _inFlight = [];
    private readonly HashSet<ushort> _down = [];
    private readonly Func<bool> _sendOnlyToGame;
    private int _tapsRunning;

    public KeyboardSink(Func<bool> sendOnlyToGame) => _sendOnlyToGame = sendOnlyToGame;
    public event Action<string>? Sent;
    public IReadOnlyCollection<ushort> HeldDown => _down;
    public bool Idle => _tapsRunning == 0;

    private Func<string, bool>? Target(Profile profile) => _sendOnlyToGame() ? profile.IsTarget : null;

    string? IKeySink.Down(ushort vk, Profile profile)
    {
        string? error;
        try { error = Keyboard.KeyDown(vk, Target(profile), profile.TargetName, _down); }
        catch (Exception ex) { error = ex.Message; }
        if (error is null)
        {
            _down.Add(vk);
            Report($"{KeyChoice.NameOf(vk)} em baixo (manter premido).");
        }
        return error;
    }

    public void Up(ushort vk)
    {
        var ok = Keyboard.KeyUp(vk);
        _down.Remove(vk);
        Report($"{KeyChoice.NameOf(vk)} em cima." + (ok ? "" : " O Windows não confirmou a libertação."));
    }

    public async void Tap(KeyStroke stroke, Profile profile, string label)
    {
        // One independent pulse per physical press; do not queue keys:
        // a delayed key must never land in a different window.
        if (!_inFlight.Add(stroke.Vk)) return;
        _tapsRunning++;
        try
        {
            var result = await Keyboard.TapAsync(stroke, Target(profile), profile.TargetName, default, _down);
            Report($"{label} → {stroke}: {result}");
        }
        catch (Exception ex) { Report("Teclado: " + ex.Message); }
        finally { _inFlight.Remove(stroke.Vk); _tapsRunning--; }
    }

    /// <summary>Último recurso (fecho ou exceção): solta tudo o que o ClickKey tem em baixo.</summary>
    public void EmergencyReleaseAll()
    {
        foreach (var vk in _down.ToArray()) { try { Keyboard.KeyUp(vk); } catch { } }
        _down.Clear();
    }

    private void Report(string text)
    {
        AppLog.Write(LogKind.Tecla, text);
        try { Sent?.Invoke(text); } catch { }
    }
}

/// <summary>Relógio real com temporizadores do Dispatcher (todo o motor corre na thread da interface).</summary>
internal sealed class DispatcherClock : IEngineClock
{
    private readonly Stopwatch _watch = Stopwatch.StartNew();
    private readonly Dispatcher _dispatcher;
    public DispatcherClock(Dispatcher dispatcher) => _dispatcher = dispatcher;
    public long NowMs => _watch.ElapsedMilliseconds;

    public IDisposable After(int milliseconds, Action action)
    {
        var timer = new DispatcherTimer(DispatcherPriority.Send, _dispatcher) { Interval = TimeSpan.FromMilliseconds(Math.Max(1, milliseconds)) };
        timer.Tick += (_, _) => { timer.Stop(); action(); };
        timer.Start();
        return new Stopper(timer);
    }

    private sealed class Stopper(DispatcherTimer timer) : IDisposable
    {
        public void Dispose() => timer.Stop();
    }
}
