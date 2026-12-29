// SPDX-License-Identifier: GPL-3.0-only
// N ligações em simultâneo (Click V1 + Play esquerdo + Play direito), cada uma com o seu
// ClickLink e religação automática própria, como na v02.
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Threading;

namespace ClickKey;

internal enum LinkState { Idle, Searching, Connecting, Connected, Waiting, Blocked }

internal sealed class DeviceSlot : INotifyPropertyChanged
{
    public DeviceSlot(SavedDevice saved) => Saved = saved;
    public SavedDevice Saved { get; }
    public string Id => Saved.Address.ToString("X12");
    public DeviceKind Kind => Saved.Kind;
    public bool IsPlay => ButtonInfo.IsPlay(Kind);
    public string KindName => ButtonInfo.KindName(Kind);
    public string Name => Saved.Name;
    public string AddressText => string.Join(":", Enumerable.Range(0, 6).Select(i => Id.Substring(i * 2, 2)));

    internal ClickDevice? Seen;
    internal CancellationTokenSource? Cts;
    internal Task? Loop;
    internal int Generation;
    internal readonly ButtonTracker Tracker = new();
    internal readonly PaddleResolver Paddles = new();
    internal string? LastPacketHex;
    internal int RepeatCount;

    private LinkState _state;
    private string _status = "Desligado";
    private int? _battery;
    private short? _rssi;
    private int _leftPaddle, _rightPaddle;

    public LinkState State { get => _state; set { if (Set(ref _state, value)) { OnChanged(nameof(IsConnected)); OnChanged(nameof(IsActive)); } } }
    public string Status { get => _status; set => Set(ref _status, value); }
    public int? Battery { get => _battery; set { if (Set(ref _battery, value)) OnChanged(nameof(BatteryText)); } }
    public short? Rssi { get => _rssi; set { if (Set(ref _rssi, value)) OnChanged(nameof(SignalText)); } }
    public string? Firmware { get => Saved.Firmware; set { if (Saved.Firmware != value) { Saved.Firmware = value; OnChanged(); OnChanged(nameof(FirmwareText)); } } }
    public int LeftPaddle { get => _leftPaddle; set => Set(ref _leftPaddle, value); }
    public int RightPaddle { get => _rightPaddle; set => Set(ref _rightPaddle, value); }
    public bool IsConnected => State == LinkState.Connected;
    /// <summary>Ligado, a ligar ou à espera de religar.</summary>
    public bool IsActive => Cts is not null;
    public string BatteryText => Battery is { } b ? b + " %" : "—";
    public string SignalText => Rssi is { } r ? r + " dBm" : "—";
    public string FirmwareText => string.IsNullOrWhiteSpace(Firmware) ? "não disponível" : Firmware!;

    public event PropertyChangedEventHandler? PropertyChanged;
    internal void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        OnChanged(name);
        return true;
    }
    internal void Refresh() { OnChanged(nameof(IsActive)); OnChanged(nameof(Name)); }
}

internal sealed class DeviceManager
{
    private readonly Dispatcher _dispatcher;
    private readonly Settings _settings;
    private Task<List<ClickDevice>>? _scan;
    private readonly CancellationTokenSource _life = new();

    public DeviceManager(Dispatcher dispatcher, Settings settings)
    {
        _dispatcher = dispatcher;
        _settings = settings;
        foreach (var saved in settings.Devices) Slots.Add(new DeviceSlot(saved));
    }

    public ObservableCollection<DeviceSlot> Slots { get; } = [];
    /// <summary>Transição de um botão físico (já sem duplicados).</summary>
    public event Action<DeviceSlot, ButtonId, bool>? Button;
    /// <summary>A ligação terminou (perdida ou desligada): o motor solta as teclas deste comando.</summary>
    public event Action<DeviceSlot>? Disconnected;
    public event Action? Changed;
    /// <summary>Verificação de segurança antes de qualquer tentativa de ligar um Play.</summary>
    public Func<bool> ZwiftRunning { get; set; } = () => false;
    public bool Closing { get; private set; }

    public IEnumerable<DeviceSlot> Plays => Slots.Where(s => s.IsPlay);
    public bool PlayActive => Plays.Any(s => s.IsActive);
    public bool AnyPlayConnected => Plays.Any(s => s.IsConnected);
    public bool ClickConnected => Slots.Any(s => s.Kind == DeviceKind.ClickV1 && s.IsConnected);

    /// <summary>Pesquisa de 8 s que encontra os três tipos de uma vez. Pedidos simultâneos partilham a mesma pesquisa.</summary>
    public Task<List<ClickDevice>> ScanAsync(CancellationToken ct)
    {
        if (_scan is null || _scan.IsCompleted) _scan = RunScanAsync();
        return _scan.WaitAsync(ct);
    }

    private async Task<List<ClickDevice>> RunScanAsync()
    {
        AppLog.Write(LogKind.Ligacao, "Pesquisa Bluetooth iniciada (8 s).");
        var found = await ClickDiscovery.ScanAsync(_life.Token);
        foreach (var d in found)
        {
            var slot = Slots.FirstOrDefault(s => s.Saved.Address == d.Address);
            if (slot is not null) { slot.Seen = d; slot.Rssi = d.Rssi; }
        }
        AppLog.Write(LogKind.Ligacao, found.Count == 0 ? "Pesquisa terminada: nenhum comando encontrado."
            : "Pesquisa terminada: " + string.Join("; ", found.Select(d => d.ToString())));
        return found;
    }

    /// <summary>Lembra o endereço de um comando encontrado.</summary>
    public DeviceSlot Remember(ClickDevice device)
    {
        var slot = Slots.FirstOrDefault(s => s.Saved.Address == device.Address);
        if (slot is null)
        {
            var saved = new SavedDevice { Address = device.Address, Name = device.Name, Kind = device.Kind };
            _settings.Devices.Add(saved);
            slot = new DeviceSlot(saved);
            Slots.Add(slot);
        }
        else { slot.Saved.Name = device.Name; slot.Saved.Kind = device.Kind; slot.Refresh(); }
        slot.Seen = device;
        slot.Rssi = device.Rssi;
        if (device.Kind == DeviceKind.ClickV1) { _settings.LastAddress = device.Address; _settings.LastName = device.Name; }
        Changed?.Invoke();
        return slot;
    }

    public async Task ForgetAsync(DeviceSlot slot)
    {
        await StopAsync(slot, "Comando esquecido.");
        Slots.Remove(slot);
        _settings.Devices.Remove(slot.Saved);
        if (slot.Kind == DeviceKind.ClickV1 && _settings.LastAddress == slot.Saved.Address)
        {
            var other = Slots.FirstOrDefault(s => s.Kind == DeviceKind.ClickV1);
            _settings.LastAddress = other?.Saved.Address;
            if (other is not null) _settings.LastName = other.Name;
        }
        Changed?.Invoke();
    }

    /// <summary>Começa a ligação (com religação automática). Os Play nunca são ligados com o Zwift aberto.</summary>
    public bool Start(DeviceSlot slot)
    {
        if (Closing || slot.IsActive) return slot.IsActive;
        if (slot.IsPlay && ZwiftRunning())
        {
            slot.State = LinkState.Blocked;
            slot.Status = "Zwift aberto: os Play ficam livres para o Zwift.";
            return false;
        }
        slot.Cts = new CancellationTokenSource();
        slot.Refresh();
        slot.Loop = RunAsync(slot, slot.Cts.Token);
        Changed?.Invoke();
        return true;
    }

    public async Task StopAsync(DeviceSlot slot, string reason)
    {
        var cts = slot.Cts;
        if (cts is null) return;
        AppLog.Write(LogKind.Ligacao, $"{slot.KindName}: {reason}");
        cts.Cancel();
        try { if (slot.Loop is not null) await slot.Loop; } catch (Exception ex) { AppLog.Write("Ao desligar: " + ex.Message); }
    }

    public async Task StopPlaysAsync(string reason) => await Task.WhenAll(Plays.Where(p => p.IsActive).Select(p => StopAsync(p, reason)).ToArray());

    /// <summary>Liga os Play conhecidos; se ainda não houver nenhum, procura-os e lembra-os.</summary>
    public async Task StartPlaysAsync()
    {
        if (Closing || ZwiftRunning()) return;
        if (!Plays.Any())
        {
            try
            {
                var found = await ScanAsync(_life.Token);
                foreach (var d in found.Where(d => ButtonInfo.IsPlay(d.Kind))) Remember(d);
                if (!Plays.Any()) { AppLog.Write(LogKind.Ligacao, "Nenhum Play encontrado. Acorda os comandos e procura na página Comandos."); return; }
            }
            catch (Exception ex) when (ex is not OperationCanceledException) { AppLog.Write(LogKind.Ligacao, "Pesquisa: " + ex.Message); return; }
        }
        // O Zwift pode ter aberto durante a pesquisa.
        if (ZwiftRunning()) return;
        foreach (var p in Plays.ToArray()) Start(p);
    }

    public async Task ShutdownAsync()
    {
        Closing = true;
        _life.Cancel();
        await Task.WhenAll(Slots.Where(s => s.IsActive).Select(s => StopAsync(s, "A aplicação vai fechar.")).ToArray());
    }

    private async Task RunAsync(DeviceSlot slot, CancellationToken ct)
    {
        var first = true;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                if (slot.IsPlay && ZwiftRunning()) { slot.State = LinkState.Blocked; slot.Status = "Zwift aberto: os Play ficam livres para o Zwift."; break; }
                var target = slot.Seen;
                if (target is null)
                {
                    // Sem resultado de pesquisa recente não se conhece o tipo de endereço: procura primeiro (como a v02).
                    slot.State = LinkState.Searching;
                    slot.Status = "A procurar o comando…";
                    try { await ScanAsync(ct); } catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                    catch (Exception ex) { slot.Status = ex.Message; AppLog.Write(LogKind.Ligacao, "Pesquisa: " + ex.Message); }
                    target = slot.Seen;
                    if (target is null)
                    {
                        slot.State = LinkState.Waiting;
                        slot.Status = "Não encontrado. Acorda o comando; nova tentativa em breve.";
                        if (!_settings.AutoReconnect && !slot.IsPlay) break;
                        await Task.Delay(2500, ct);
                        continue;
                    }
                }
                var generation = ++slot.Generation;
                slot.State = LinkState.Connecting;
                slot.Status = first ? "A ligar…" : "A tentar voltar a ligar…";
                ResetButtons(slot);
                try
                {
                    var incoming = new Queue<byte[]>();
                    var ready = false;
                    await using (var link = await ClickLink.ConnectAsync(target, bytes => _dispatcher.BeginInvoke(() =>
                    {
                        if (generation != slot.Generation || ct.IsCancellationRequested) return;
                        if (!ready) incoming.Enqueue(bytes); else ProcessPacket(slot, bytes);
                    }), ct))
                    {
                        if (slot.IsPlay && ZwiftRunning()) { AppLog.Write(LogKind.Ligacao, "O Zwift abriu durante a ligação: Play libertados."); break; }
                        slot.Firmware = link.Firmware ?? slot.Firmware;
                        slot.State = LinkState.Connected;
                        slot.Status = "Ligado";
                        AppLog.Write(LogKind.Ligacao, $"Ligado a {slot.Name} ({slot.KindName}, {slot.AddressText})" +
                            (link.Firmware is null ? "" : ", firmware " + link.Firmware) +
                            (link.ServiceUsed == PlayProtocol.ServiceFw2 ? ", serviço FC82" : "") + ".");
                        Changed?.Invoke();
                        ready = true;
                        while (incoming.TryDequeue(out var packet)) ProcessPacket(slot, packet);
                        await link.Lost.Task.WaitAsync(ct);
                        ready = false;
                    }
                    AppLog.Write(LogKind.Ligacao, $"{slot.KindName}: a ligação Bluetooth foi interrompida. Acorda o comando.");
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (OperationCanceledException) { AppLog.Write(LogKind.Ligacao, $"{slot.KindName} não respondeu dentro de 30 segundos. Acorda-o e confirma que não está ligado a outra aplicação."); }
                catch (Exception ex) { slot.Status = ex.Message; AppLog.Write(LogKind.Ligacao, $"{slot.KindName}: {ex.Message}"); AppLog.Write(ex.ToString()); }
                finally { ++slot.Generation; ReleaseButtons(slot); }
                if (ct.IsCancellationRequested || !_settings.AutoReconnect) break;
                first = false;
                slot.State = LinkState.Waiting;
                slot.Status = "À espera do comando… nova tentativa automática.";
                Changed?.Invoke();
                await Task.Delay(2500, ct);
                // Como a v02: volta a procurar; se não o encontrar, tenta com o resultado anterior.
                try { await ScanAsync(ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
                catch (Exception ex) { AppLog.Write(LogKind.Ligacao, "Reconexão: " + ex.Message); }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex) { AppLog.Write(LogKind.Ligacao, $"{slot.KindName}: {ex.Message}"); }
        finally
        {
            ReleaseButtons(slot);
            slot.Cts?.Dispose();
            slot.Cts = null;
            slot.Loop = null;
            if (slot.State != LinkState.Blocked) { slot.State = LinkState.Idle; slot.Status = "Desligado"; }
            slot.Refresh();
            Changed?.Invoke();
        }
    }

    private void ResetButtons(DeviceSlot slot)
    {
        slot.Tracker.Reset();
        slot.Paddles.Reset();
        slot.LeftPaddle = slot.RightPaddle = 0;
    }

    /// <summary>Ao perder a ligação: apaga os botões acesos e pede ao motor que solte as teclas.</summary>
    private void ReleaseButtons(DeviceSlot slot)
    {
        // Primeiro o motor solta as teclas e esquece as pressões (sem gerar toques novos);
        // só depois os botões desenhados se apagam.
        Disconnected?.Invoke(slot);
        var (_, released) = slot.Tracker.Update(ButtonSet.Empty);
        foreach (var id in released.Items()) Button?.Invoke(slot, id, false);
        ResetButtons(slot);
    }

    internal void ProcessPacket(DeviceSlot slot, byte[] bytes)
    {
        var kind = PlayProtocol.Classify(bytes);
        if (kind is ZwiftMessage.KeepAlive or ZwiftMessage.Empty) return;
        LogPacket(slot, bytes);
        ButtonSet state;
        switch (kind)
        {
            case ZwiftMessage.Handshake:
                AppLog.Write(LogKind.Ligacao, $"{slot.KindName}: resposta à saudação RideOn recebida.");
                return;
            case ZwiftMessage.Battery:
                if (PlayProtocol.TryParseBattery(bytes, out var pct)) slot.Battery = pct;
                return;
            case ZwiftMessage.Click when slot.Kind == DeviceKind.ClickV1:
                if (!ClickProtocol.TryParse(bytes, out var click))
                {
                    AppLog.Write(LogKind.Pacote, "Mensagem do Click incompleta ou desconhecida: " + Convert.ToHexString(bytes));
                    return;
                }
                state = ButtonSet.Empty;
                if (click.Plus) state = state.With(ButtonId.C_Plus);
                if (click.Minus) state = state.With(ButtonId.C_Minus);
                break;
            case ZwiftMessage.Play when slot.IsPlay:
                if (!PlayProtocol.TryParsePlay(bytes, out var play))
                {
                    AppLog.Write(LogKind.Pacote, $"{slot.KindName}: mensagem 0x07 rejeitada: {Convert.ToHexString(bytes)}");
                    return;
                }
                state = play.Digital.Union(slot.Paddles.Resolve(play.Paddles, _settings.PaddleThreshold));
                UpdatePaddles(slot, play);
                break;
            case ZwiftMessage.Ride when slot.IsPlay:
                if (!PlayProtocol.TryParseRide(bytes, out var ride))
                {
                    AppLog.Write(LogKind.Pacote, $"{slot.KindName}: mensagem 0x23 rejeitada: {Convert.ToHexString(bytes)}");
                    return;
                }
                state = ride.Digital.Union(slot.Paddles.Resolve(ride.Paddles, _settings.PaddleThresholdFw2));
                UpdatePaddles(slot, ride);
                break;
            default:
                return;
        }
        var (pressed, released) = slot.Tracker.Update(state);
        foreach (var id in released.Items()) { AppLog.Write(LogKind.Botao, $"{ButtonInfo.Title(id)} solto."); Button?.Invoke(slot, id, false); }
        foreach (var id in pressed.Items()) { AppLog.Write(LogKind.Botao, $"{ButtonInfo.Title(id)} premido."); Button?.Invoke(slot, id, true); }
    }

    private static void UpdatePaddles(DeviceSlot slot, PlayReport report)
    {
        foreach (var p in report.Paddles)
        {
            if (p.Right) slot.RightPaddle = p.Value; else slot.LeftPaddle = p.Value;
            if (p.Value != 0 && Math.Abs(p.Value) >= 10)
                AppLog.Write(LogKind.Botao, $"Patilha {(p.Right ? "direita" : "esquerda")}: valor {p.Value:+#;-#;0} ({(PlayProtocol.PaddleButton(p.Right, p.Value) is ButtonId.L_PaddleIn or ButtonId.R_PaddleIn ? "para dentro" : "para fora")}).");
        }
    }

    private static void LogPacket(DeviceSlot slot, byte[] bytes)
    {
        // O comando repete a mesma mensagem várias vezes: regista só as mudanças.
        var hex = Convert.ToHexString(bytes);
        if (hex == slot.LastPacketHex) { slot.RepeatCount++; return; }
        slot.LastPacketHex = hex;
        slot.RepeatCount = 0;
        AppLog.Write(LogKind.Pacote, $"{slot.KindName} ← {string.Join(' ', Enumerable.Range(0, bytes.Length).Select(i => hex.Substring(i * 2, 2)))}");
    }
}
