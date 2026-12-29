// SPDX-License-Identifier: GPL-3.0-only
// Liga o motor de ações, os comandos Bluetooth, as regras de ligação e a interface.
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;

namespace ClickKey;

internal enum StatusTone { Ready, Waiting, Warning, Paused }

internal sealed class AppController : INotifyPropertyChanged
{
    public static AppController Instance { get; private set; } = null!;

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _processTimer;
    private readonly DispatcherTimer _foregroundTimer;
    private readonly DispatcherTimer _saveTimer;
    private readonly WinEventDelegate _winEvent;
    private IntPtr _hook;
    private IntPtr _lastForeground;
    private GameSnapshot _snapshot;
    private bool _snapshotBusy;
    private readonly int _ownProcessId = Environment.ProcessId;

    public AppController(Dispatcher dispatcher, bool preview)
    {
        Instance = this;
        _dispatcher = dispatcher;
        Preview = preview;
        if (preview) AppLog.Persist = false;
        AppLog.Entry += e => _dispatcher.BeginInvoke(() => AddLog(e));
        Settings = preview ? Settings.Load(Path.Combine(Path.GetTempPath(), "ClickKey-preview-" + Environment.ProcessId)) : Settings.Load();
        Sink = new KeyboardSink(() => Settings.ZwiftOnly);
        Sink.Sent += t => _dispatcher.BeginInvoke(() => LastAction = t);
        Engine = new ActionEngine(Sink, new DispatcherClock(dispatcher));
        Engine.Log += m => AppLog.Write(LogKind.Tecla, m);
        Devices = new DeviceManager(dispatcher, Settings) { ZwiftRunning = GameProcesses.ZwiftRunning };
        Devices.Button += OnButton;
        Devices.Disconnected += slot => Engine.DeviceDisconnected(slot.Id);
        Devices.Changed += () => { RequestSave(); UpdateStatus(); };
        Policy = new PlayConnectionPolicy { AutoConnect = Settings.AutoConnectPlay };
        Supervisor = new GameSupervisor(Policy, () => _snapshot, () => Devices.PlayActive,
            reason => { AppLog.Write(LogKind.Ligacao, reason); _ = Devices.StartPlaysAsync(); },
            reason => { AppLog.Write(LogKind.Ligacao, reason); _ = Devices.StopPlaysAsync(reason); },
            reason => Engine.ReleaseAll(reason));

        _processTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromSeconds(2) };
        _processTimer.Tick += (_, _) => _ = CheckProcessesAsync();
        _foregroundTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
        _foregroundTimer.Tick += (_, _) => CheckForeground();
        _saveTimer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(400) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        _winEvent = (_, _, _, _, _, _, _) => CheckForeground();
        // Só depois dos temporizadores: ApplyProfile pede para guardar as definições.
        ApplyProfile(Settings.Profiles.First(p => p.Id == Settings.ActiveProfileId), log: false);
    }

    public bool Preview { get; }
    public Settings Settings { get; }
    public KeyboardSink Sink { get; }
    public ActionEngine Engine { get; }
    public DeviceManager Devices { get; }
    public PlayConnectionPolicy Policy { get; }
    public GameSupervisor Supervisor { get; }
    public ObservableCollection<LogEntry> Log { get; } = [];
    /// <summary>Botão físico premido/solto: o botão desenhado acende.</summary>
    public event Action<ButtonId, bool>? ButtonVisual;
    /// <summary>O perfil ativo ou os seus mapeamentos mudaram.</summary>
    public event Action? ProfileChanged;

    public void Start()
    {
        if (Preview) { UpdateStatus(); return; }
        _hook = SetWinEventHook(3 /* EVENT_SYSTEM_FOREGROUND */, 3, IntPtr.Zero, _winEvent, 0, 0, 0 /* WINEVENT_OUTOFCONTEXT */);
        _processTimer.Start();
        _foregroundTimer.Start();
        _ = CheckProcessesAsync();
        AppLog.Write("ClickKey 2.0 iniciado. Definições guardadas automaticamente. Aplicação independente, sem subscrição.");
        // Como a v02: volta a ligar ao último Click V1.
        if (Settings.AutoReconnect && Settings.LastAddress is { } address &&
            Devices.Slots.FirstOrDefault(s => s.Saved.Address == address && s.Kind == DeviceKind.ClickV1) is { } click)
            Devices.Start(click);
        UpdateStatus();
    }

    // ---------------- Botões ----------------

    private void OnButton(DeviceSlot slot, ButtonId id, bool down)
    {
        if (down) Engine.ButtonDown(slot.Id, id); else Engine.ButtonUp(slot.Id, id);
        ButtonVisual?.Invoke(id, down);
        if (down) LastAction = $"{ButtonInfo.Title(id)} → {ActiveProfile.Get(id).Describe()}" + (Paused ? " (pausado)" : "");
    }

    // ---------------- Perfis ----------------

    private Profile _active = null!;
    public Profile ActiveProfile { get => _active; private set { _active = value; OnChanged(); OnChanged(nameof(ProfileModeText)); } }
    public bool AutoProfile
    {
        get => Settings.AutoProfile;
        set { if (Settings.AutoProfile == value) return; Settings.AutoProfile = value; OnChanged(); OnChanged(nameof(ProfileModeText)); RequestSave(); if (value) { _lastForeground = IntPtr.Zero; CheckForeground(); } }
    }
    public string ProfileModeText => (AutoProfile ? "Automático" : "Manual") + " · " + ActiveProfile.Name;

    public void SelectProfile(Profile profile)
    {
        AutoProfile = false;
        ApplyProfile(profile);
    }

    private void ApplyProfile(Profile profile, bool log = true)
    {
        Engine.SetProfile(profile);
        if (ReferenceEquals(_active, profile)) return;
        ActiveProfile = profile;
        Settings.ActiveProfileId = profile.Id;
        RequestSave();
        if (log) AppLog.Write($"Perfil ativo: {profile.Name} ({(AutoProfile ? "automático" : "manual")}).");
        ProfileChanged?.Invoke();
        UpdateStatus();
    }

    /// <summary>Depois de editar um perfil (mapeamentos, nome, destinos).</summary>
    public void ProfileEdited(Profile profile)
    {
        RequestSave();
        if (ReferenceEquals(profile, ActiveProfile)) { OnChanged(nameof(ActiveProfile)); OnChanged(nameof(ProfileModeText)); }
        ProfileChanged?.Invoke();
    }

    public void ProfilesChanged()
    {
        if (!Settings.Profiles.Contains(ActiveProfile)) ApplyProfile(Settings.Profiles.First());
        RequestSave();
        ProfileChanged?.Invoke();
    }

    // ---------------- Pausa ----------------

    public bool Paused => Engine.Paused;
    public void TogglePause()
    {
        Engine.SetPaused(!Engine.Paused);
        AppLog.Write(Engine.Paused ? "Envio de teclas pausado." : "Envio de teclas retomado.");
        OnChanged(nameof(Paused));
        UpdateStatus();
    }

    // ---------------- Play: ligação manual ----------------

    public string PlayButtonText => Devices.PlayActive ? "Libertar Play" : "Ligar Play agora";

    public async Task TogglePlayAsync()
    {
        if (Devices.PlayActive) await ReleasePlayAsync();
        else await ConnectPlayAsync();
    }

    public async Task ConnectPlayAsync()
    {
        var snapshot = await Task.Run(TakeSnapshot);
        if (!Policy.RequestConnect(snapshot))
        {
            AppLog.Write(LogKind.Ligacao, "O Zwift está aberto: os Play ficam ligados diretamente ao Zwift. Fecha o Zwift para os usar com o ClickKey.");
            LastAction = "Zwift aberto: os Play não são ligados.";
            return;
        }
        _snapshot = snapshot;
        Supervisor.Tick();
        UpdateStatus();
    }

    public async Task ReleasePlayAsync()
    {
        Policy.RequestRelease();
        Engine.ReleaseAll("Play libertados");
        await Devices.StopPlaysAsync("Play libertados manualmente.");
        UpdateStatus();
    }

    public void SetAutoConnectPlay(bool value)
    {
        Settings.AutoConnectPlay = value;
        Policy.AutoConnect = value;
        RequestSave();
    }

    // ---------------- Processos (a cada 2 s) e janela ativa ----------------

    public bool ZwiftRunning => _snapshot.ZwiftRunning;
    public bool MyWhooshRunning => _snapshot.MyWhooshRunning;
    private string _foregroundProcess = "";
    public string ForegroundProcess { get => _foregroundProcess; private set => Set(ref _foregroundProcess, value); }

    private IEnumerable<string> MyWhooshNames() =>
        ProfileDefaults.MyWhooshProcesses.Concat(Settings.Profiles.Where(p => p.Base == "MyWhoosh").SelectMany(p => p.Targets)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

    private GameSnapshot TakeSnapshot() => GameProcesses.Snapshot(MyWhooshNames());

    private async Task CheckProcessesAsync()
    {
        if (_snapshotBusy || Devices.Closing) return;
        _snapshotBusy = true;
        try
        {
            var names = MyWhooshNames();
            var snapshot = await Task.Run(() => GameProcesses.Snapshot(names));
            if (snapshot != _snapshot)
            {
                if (snapshot.ZwiftRunning != _snapshot.ZwiftRunning) AppLog.Write(LogKind.Ligacao, snapshot.ZwiftRunning ? "Zwift aberto." : "Zwift fechado.");
                if (snapshot.MyWhooshRunning != _snapshot.MyWhooshRunning) AppLog.Write(LogKind.Ligacao, snapshot.MyWhooshRunning ? "MyWhoosh aberto." : "MyWhoosh fechado.");
            }
            _snapshot = snapshot;
            Supervisor.Tick();
            OnChanged(nameof(ZwiftRunning));
            OnChanged(nameof(MyWhooshRunning));
            UpdateStatus();
        }
        catch (Exception ex) { AppLog.Write("Verificação de processos: " + ex.Message); }
        finally { _snapshotBusy = false; }
    }

    private void CheckForeground()
    {
        var hwnd = Keyboard.ForegroundWindow();
        if (hwnd == _lastForeground) return;
        _lastForeground = hwnd;
        var name = ProcessName(hwnd, out var pid);
        ForegroundProcess = name;
        var own = pid == _ownProcessId;
        if (AutoProfile && !own && name.Length > 0)
        {
            var match = Settings.Profiles.FirstOrDefault(p => p.Auto && p.IsTarget(name));
            if (match is not null && !ReferenceEquals(match, ActiveProfile)) ApplyProfile(match);
        }
        // Com «apenas com o jogo em primeiro plano» desligado, qualquer mudança de janela muda o destino.
        Engine.ForegroundChanged(Settings.ZwiftOnly && ActiveProfile.IsTarget(name));
        UpdateStatus();
    }

    private static string ProcessName(IntPtr hwnd, out int pid)
    {
        pid = 0;
        try
        {
            GetWindowThreadProcessId(hwnd, out var id);
            pid = (int)id;
            using var p = Process.GetProcessById(pid);
            return p.ProcessName;
        }
        catch { return ""; }
    }

    // ---------------- Estado para a interface ----------------

    private string _statusTitle = "À espera do jogo";
    private string _statusDetail = "";
    private StatusTone _statusTone = StatusTone.Waiting;
    private string _lastAction = "Nenhuma pressão recebida nesta sessão.";
    public string StatusTitle { get => _statusTitle; private set => Set(ref _statusTitle, value); }
    public string StatusDetail { get => _statusDetail; private set => Set(ref _statusDetail, value); }
    public StatusTone StatusTone { get => _statusTone; private set => Set(ref _statusTone, value); }
    public string LastAction { get => _lastAction; set => Set(ref _lastAction, value); }

    public void UpdateStatus()
    {
        var click = Devices.ClickConnected;
        var plays = Devices.AnyPlayConnected;
        var playsBusy = Devices.PlayActive && !plays;
        if (Paused)
        {
            (StatusTitle, StatusTone) = ("Teclas em pausa", StatusTone.Paused);
            StatusDetail = "Os comandos continuam ligados, mas nenhuma tecla é enviada. Carrega em «Retomar teclas».";
        }
        else if (MyWhooshRunning && !ZwiftRunning && plays)
        {
            (StatusTitle, StatusTone) = ("Pronto: os teus botões chegam ao MyWhoosh", StatusTone.Ready);
            StatusDetail = "Coloca a janela do MyWhoosh em primeiro plano. Perfil: " + ActiveProfile.Name + ".";
        }
        else if (ZwiftRunning && click)
        {
            (StatusTitle, StatusTone) = ("Zwift: Click V1 ligado", StatusTone.Ready);
            StatusDetail = "Os Play ficam ligados diretamente ao Zwift; o ClickKey não lhes toca. Perfil: " + ActiveProfile.Name + ".";
        }
        else if (ZwiftRunning)
        {
            (StatusTitle, StatusTone) = ("Zwift aberto", StatusTone.Warning);
            StatusDetail = "O Click V1 ainda não está ligado. Acorda-o; a ligação é automática se o tiveres ligado antes.";
        }
        else if (MyWhooshRunning && playsBusy)
        {
            (StatusTitle, StatusTone) = ("MyWhoosh aberto: a ligar os Play…", StatusTone.Warning);
            StatusDetail = "Acorda os dois Play (carrega num botão de cada).";
        }
        else if (MyWhooshRunning)
        {
            (StatusTitle, StatusTone) = ("MyWhoosh aberto", StatusTone.Warning);
            StatusDetail = Policy.ManualReleased ? "Play libertados. Usa «Ligar Play agora» para os voltar a ligar."
                : Settings.AutoConnectPlay ? "À procura dos Play… Acorda-os e confirma que não estão ligados a outra aplicação."
                : "A ligação automática dos Play está desativada (página Comandos).";
        }
        else
        {
            (StatusTitle, StatusTone) = ("À espera do jogo", StatusTone.Waiting);
            StatusDetail = (click ? "Click V1 ligado. " : "") + (plays ? "Play ligados (manual). " : "") +
                "Abre o Zwift ou o MyWhoosh. Os Play só são ligados quando o MyWhoosh abrir.";
        }
        OnChanged(nameof(PlayButtonText));
    }

    private void AddLog(LogEntry entry)
    {
        Log.Add(entry);
        while (Log.Count > 3000) Log.RemoveAt(0);
    }

    // ---------------- Definições ----------------

    public void RequestSave()
    {
        if (Preview) return;
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    public void SaveNow()
    {
        if (Preview) return;
        try { Settings.Save(); } catch (Exception ex) { AppLog.Write("Não foi possível guardar as definições: " + ex.Message); }
    }

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public void SetStartWithWindows(bool value)
    {
        Settings.StartWithWindows = value;
        RequestSave();
        if (Preview) return;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value) key.SetValue("ClickKey", $"\"{Environment.ProcessPath}\" --minimized");
            else key.DeleteValue("ClickKey", false);
        }
        catch (Exception ex) { AppLog.Write("Arranque com o Windows: " + ex.Message); }
    }

    /// <summary>Envia uma tecla para a caixa de teste interna (janela do próprio ClickKey).</summary>
    public async Task<string> TestKeyAsync(KeyStroke stroke, IntPtr window)
    {
        var result = await Keyboard.TapAsync(stroke, null, "", window, Sink.HeldDown);
        AppLog.Write(LogKind.Tecla, $"Teste: {stroke} → {result}");
        return result;
    }

    // ---------------- Fecho ----------------

    private bool _shutdown;
    public async Task ShutdownAsync()
    {
        if (_shutdown) return;
        _shutdown = true;
        _processTimer.Stop();
        _foregroundTimer.Stop();
        if (_hook != IntPtr.Zero) { UnhookWinEvent(_hook); _hook = IntPtr.Zero; }
        Engine.Shutdown();
        Sink.EmergencyReleaseAll();
        try { await Devices.ShutdownAsync().WaitAsync(TimeSpan.FromSeconds(8)); }
        catch (Exception ex) { AppLog.Write("Ao sair: " + ex.Message); }
        for (var i = 0; i < 50 && !Sink.Idle; i++) await Task.Delay(10);
        _saveTimer.Stop();
        SaveNow();
    }

    /// <summary>Exceção não tratada: solta tudo imediatamente, sem esperar por nada.</summary>
    public void EmergencyRelease()
    {
        try { Engine.ReleaseAll("erro inesperado"); } catch { }
        try { Sink.EmergencyReleaseAll(); } catch { }
    }

    // ---------------- INotifyPropertyChanged ----------------

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnChanged([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        OnChanged(name);
    }

    private delegate void WinEventDelegate(IntPtr hook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint thread, uint time);
    [DllImport("user32.dll")] private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr module, WinEventDelegate callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] private static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
}
