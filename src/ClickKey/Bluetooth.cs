// SPDX-License-Identifier: GPL-3.0-only
// v02 generalizada para N dispositivos: Click V1 + Play esquerdo + Play direito (1.x ou 2.x).
using System.Collections.Concurrent;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace ClickKey;

internal sealed record ClickDevice(ulong Address, string Name, short Rssi, BluetoothAddressType AddressType, DeviceKind Kind = DeviceKind.ClickV1)
{
    public override string ToString() => $"{Name}  ·  {ButtonInfo.KindName(Kind)}  ·  {Address:X12}  ·  {Rssi} dBm";
}

internal static class ClickDiscovery
{
    internal static bool IsV1(string name, byte[]? manufacturerData) => Classify(name, manufacturerData) == DeviceKind.ClickV1;

    /// <summary>
    /// O primeiro byte dos dados do fabricante 0x094A identifica o tipo:
    /// 0x09 Click V1, 0x03 Play esquerdo, 0x02 Play direito, 0x0E Play 2.x.
    /// Ride (0x07/0x08) e Click V2 (0x0A/0x0B) ficam fora de âmbito.
    /// </summary>
    internal static DeviceKind? Classify(string name, byte[]? manufacturerData)
    {
        if (manufacturerData is { Length: > 0 })
            return manufacturerData[0] switch
            {
                0x09 => DeviceKind.ClickV1,
                0x03 => DeviceKind.PlayLeft,
                0x02 => DeviceKind.PlayRight,
                0x0E => DeviceKind.PlayFw2,
                _ => null,
            };
        // Sem dados do fabricante só é possível reconhecer o Click V1 pelo nome (como na v02).
        return !name.Contains("v2", StringComparison.OrdinalIgnoreCase) &&
            (name.StartsWith("Zwift Click", StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith("ZwiftClick", StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith("BC1", StringComparison.OrdinalIgnoreCase)) ? DeviceKind.ClickV1 : null;
    }

    private static string DefaultName(DeviceKind kind) => kind switch
    {
        DeviceKind.ClickV1 => "Zwift Click V1",
        DeviceKind.PlayLeft => "Zwift Play (esquerdo)",
        DeviceKind.PlayRight => "Zwift Play (direito)",
        _ => "Zwift Play",
    };

    public static async Task<List<ClickDevice>> ScanAsync(CancellationToken ct, int seconds = 8)
    {
        var adapter = await BluetoothAdapter.GetDefaultAsync().AsTask(ct);
        if (adapter is null || !adapter.IsLowEnergySupported || !adapter.IsCentralRoleSupported)
            throw new InvalidOperationException("Não foi encontrado um adaptador Bluetooth LE compatível. Confirma o Bluetooth e o respetivo controlador no Windows.");
        var devices = new ConcurrentDictionary<ulong, ClickDevice>();
        var rejected = new ConcurrentDictionary<ulong, bool>();
        var stopped = new TaskCompletionSource<BluetoothError>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, e) =>
        {
            try
            {
                var name = e.Advertisement.LocalName ?? "";
                var data = e.Advertisement.ManufacturerData.FirstOrDefault(m => m.CompanyId == 0x094a);
                var payload = data?.Data.ToArray();
                var kind = Classify(name, payload);
                if (payload is { Length: > 0 } && kind is null) { rejected[e.BluetoothAddress] = true; devices.TryRemove(e.BluetoothAddress, out var _removed); return; }
                if (kind is null || rejected.ContainsKey(e.BluetoothAddress)) return;
                // A resposta ativa pode trazer só o nome: mantém o tipo e o nome já conhecidos.
                devices.AddOrUpdate(e.BluetoothAddress,
                    _ => new(e.BluetoothAddress, string.IsNullOrWhiteSpace(name) ? DefaultName(kind.Value) : name, e.RawSignalStrengthInDBm, e.BluetoothAddressType, kind.Value),
                    (_, old) => old with
                    {
                        Rssi = e.RawSignalStrengthInDBm,
                        Name = string.IsNullOrWhiteSpace(name) ? old.Name : name,
                        Kind = payload is { Length: > 0 } ? kind.Value : old.Kind,
                    });
            }
            catch (Exception ex) { AppLog.Write("Anúncio Bluetooth ignorado: " + ex.Message); }
        };
        watcher.Stopped += (_, e) => stopped.TrySetResult(e.Error);
        try
        {
            watcher.Start();
            var delay = Task.Delay(TimeSpan.FromSeconds(seconds), ct);
            var completed = await Task.WhenAny(delay, stopped.Task);
            ct.ThrowIfCancellationRequested();
            if (completed == stopped.Task && await stopped.Task != BluetoothError.Success)
                throw new InvalidOperationException("A pesquisa Bluetooth foi interrompida pelo Windows: " + await stopped.Task + ". Confirma que o Bluetooth está ligado.");
        }
        finally { if (watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started) watcher.Stop(); }
        return devices.Values.OrderBy(d => d.Kind).ThenByDescending(d => d.Rssi).ToList();
    }
}

internal sealed class ClickLink : IAsyncDisposable
{
    private static readonly Guid DeviceInformation = new("0000180a-0000-1000-8000-00805f9b34fb");
    private static readonly Guid FirmwareRevision = new("00002a26-0000-1000-8000-00805f9b34fb");
    private BluetoothLEDevice? _device;
    private GattDeviceService? _service;
    private GattSession? _session;
    private readonly List<GattCharacteristic> _subscriptions = [];
    private bool _ready;
    private bool _disposed;
    public event Action<byte[]>? Packet;
    public TaskCompletionSource<bool> Lost { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public string? Firmware { get; private set; }
    public Guid ServiceUsed { get; private set; }

    public static async Task<ClickLink> ConnectAsync(ClickDevice target, Action<byte[]> onPacket, CancellationToken ct)
    {
        var link = new ClickLink();
        link.Packet += onPacket;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try { await link.OpenAsync(target, timeout.Token); return link; }
        catch { await link.DisposeAsync(); throw; }
    }

    private static string DeviceLabel(DeviceKind kind) => kind == DeviceKind.ClickV1 ? "o Click" : "os Play";

    private async Task OpenAsync(ClickDevice target, CancellationToken ct)
    {
        // Called from the UI thread, so Windows may display any required consent dialog.
        _device = await BluetoothLEDevice.FromBluetoothAddressAsync(target.Address, target.AddressType).AsTask(ct);
        if (_device is null) throw new InvalidOperationException("O Windows não conseguiu abrir " + DeviceLabel(target.Kind) + ". Acorda o comando e fecha outras aplicações que o estejam a utilizar.");
        _device.ConnectionStatusChanged += ConnectionChanged;
        _session = await GattSession.FromDeviceIdAsync(_device.BluetoothDeviceId).AsTask(ct);
        if (_session is not null && _session.CanMaintainConnection) _session.MaintainConnection = true;
        // No firmware 2.x tenta primeiro o serviço FC82 e só depois o anterior.
        Guid[] candidates = target.Kind == DeviceKind.PlayFw2 ? [PlayProtocol.ServiceFw2, ClickProtocol.Service] : [ClickProtocol.Service];
        GattCommunicationStatus lastStatus = GattCommunicationStatus.Success;
        foreach (var uuid in candidates)
        {
            var result = await _device.GetGattServicesForUuidAsync(uuid, BluetoothCacheMode.Uncached).AsTask(ct);
            lastStatus = result.Status;
            if (result.Status == GattCommunicationStatus.Success && result.Services.Count > 0)
            {
                _service = result.Services[0];
                foreach (var extra in result.Services.Skip(1)) extra.Dispose();
                ServiceUsed = uuid;
                break;
            }
        }
        if (_service is null)
        {
            if (target.Kind == DeviceKind.PlayFw2)
                throw new InvalidOperationException("Os Play não apresentam o serviço esperado (" + lastStatus + "). O firmware pode ser mais recente do que o suportado (até 2.0.1). Confirma que não estão ligados ao Zwift ou ao Companion.");
            throw new InvalidOperationException((target.Kind == DeviceKind.ClickV1 ? "Serviço do Click V1" : "Serviço dos Play") + " indisponível (" + lastStatus + "). Acorda o comando e verifica se está livre noutra aplicação.");
        }
        var chars = await _service.GetCharacteristicsAsync(BluetoothCacheMode.Uncached).AsTask(ct);
        if (chars.Status != GattCommunicationStatus.Success) throw new InvalidOperationException("Não foi possível ler as características Bluetooth: " + chars.Status);
        var notify = chars.Characteristics.FirstOrDefault(c => c.Uuid == ClickProtocol.Notify);
        var indicate = chars.Characteristics.FirstOrDefault(c => c.Uuid == ClickProtocol.Indicate);
        var write = chars.Characteristics.FirstOrDefault(c => c.Uuid == ClickProtocol.Write);
        if (notify is null || indicate is null || write is null) throw new InvalidOperationException("O dispositivo não apresenta as características esperadas de " + ButtonInfo.KindName(target.Kind) + ".");
        await SubscribeAsync(notify, GattClientCharacteristicConfigurationDescriptorValue.Notify, ct);
        await SubscribeAsync(indicate, GattClientCharacteristicConfigurationDescriptorValue.Indicate, ct);
        using var writer = new DataWriter();
        writer.WriteBytes(ClickProtocol.Start);
        var option = write.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)
            ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse;
        var sent = await write.WriteValueAsync(writer.DetachBuffer(), option).AsTask(ct);
        if (sent != GattCommunicationStatus.Success) throw new InvalidOperationException("Não foi possível iniciar " + DeviceLabel(target.Kind) + ": " + sent);
        _ready = true;
        if (_device.ConnectionStatus == BluetoothConnectionStatus.Disconnected) Lost.TrySetResult(true);
        await ReadFirmwareAsync(ct);
    }

    /// <summary>Revisão de firmware (Device Information 0x180A / 0x2A26), se o comando a disponibilizar.</summary>
    private async Task ReadFirmwareAsync(CancellationToken ct)
    {
        if (_device is null) return;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(3));
        try
        {
            var services = await _device.GetGattServicesForUuidAsync(DeviceInformation, BluetoothCacheMode.Cached).AsTask(timeout.Token);
            if (services.Status != GattCommunicationStatus.Success || services.Services.Count == 0) return;
            using var info = services.Services[0];
            foreach (var extra in services.Services.Skip(1)) extra.Dispose();
            var chars = await info.GetCharacteristicsForUuidAsync(FirmwareRevision, BluetoothCacheMode.Cached).AsTask(timeout.Token);
            if (chars.Status != GattCommunicationStatus.Success || chars.Characteristics.Count == 0) return;
            var value = await chars.Characteristics[0].ReadValueAsync(BluetoothCacheMode.Cached).AsTask(timeout.Token);
            if (value.Status == GattCommunicationStatus.Success)
                Firmware = System.Text.Encoding.UTF8.GetString(value.Value.ToArray()).Trim('\0', ' ');
        }
        catch (Exception ex) when (!ct.IsCancellationRequested) { AppLog.Write("Revisão de firmware não disponível: " + ex.Message); }
    }

    private async Task SubscribeAsync(GattCharacteristic c, GattClientCharacteristicConfigurationDescriptorValue mode, CancellationToken ct)
    {
        c.ValueChanged += ValueChanged;
        _subscriptions.Add(c);
        var status = await c.WriteClientCharacteristicConfigurationDescriptorAsync(mode).AsTask(ct);
        if (status != GattCommunicationStatus.Success) throw new InvalidOperationException("Não foi possível ativar as notificações do comando: " + status);
    }

    private void ValueChanged(GattCharacteristic sender, GattValueChangedEventArgs e)
    {
        if (_disposed) return;
        try { Packet?.Invoke(e.CharacteristicValue.ToArray()); }
        catch (Exception ex) { AppLog.Write("Notificação Bluetooth: " + ex.Message); }
    }

    private void ConnectionChanged(BluetoothLEDevice sender, object args)
    {
        if (_ready && !_disposed && sender.ConnectionStatus == BluetoothConnectionStatus.Disconnected) Lost.TrySetResult(true);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        _ready = false;
        if (_device is not null) _device.ConnectionStatusChanged -= ConnectionChanged;
        foreach (var c in _subscriptions) c.ValueChanged -= ValueChanged;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        foreach (var c in _subscriptions)
        {
            try { await c.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.None).AsTask(timeout.Token); }
            catch { /* Disposal still proceeds if the peripheral has gone to sleep. */ }
        }
        _subscriptions.Clear();
        try { if (_session is not null) _session.MaintainConnection = false; } catch { }
        _session?.Dispose();
        _service?.Dispose();
        _device?.Dispose();
        Packet = null;
    }
}
