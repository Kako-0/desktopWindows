using DepthClockWin.Core.Depth;
using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;
using DepthClockWin.Depth;
using DepthClockWin.Tray;

namespace DepthClockWin.App;

/// <summary>
/// Orquestrador (spec 01): reage a eventos dos componentes, decide o que recalcular e publica o
/// <see cref="ClockFrameState"/>. Os componentes (overlay, bandeja, wallpaper, pipeline, sugestão)
/// são conectados aqui conforme cada fase é implementada.
/// </summary>
public sealed class AppController
{
    private const string Component = "App";

    private readonly SettingsStore _settings;
    private readonly ILog _log;
    private readonly DepthCoordinator? _depth;
    private readonly Lock _gate = new();
    private ClockFrameState _frame = new();
    private DepthState _depthState = DepthState.Initial;
    private Cutout? _cutout;
    private string? _lastMonitor;

    public AppController(SettingsStore settings, ILog log) : this(settings, log, depth: null)
    {
    }

    internal AppController(SettingsStore settings, ILog log, DepthCoordinator? depth)
    {
        _settings = settings;
        _log = log;
        _depth = depth;
        _settings.Changed += OnSettingsChanged;
        if (_depth is not null)
        {
            _depth.StateChanged += OnDepthChanged;
            _depth.CutoutReady += OnCutoutReady;
            _depth.NoticeRequested += OnDepthNotice;
        }
    }

    public ClockFrameState Frame => Volatile.Read(ref _frame);

    /// <summary>Configurações atuais (fonte única, F3-51).</summary>
    public AppSettings Settings => _settings.Current;

    /// <summary>Configurações gravadas. Disparado na thread que fez a mudança.</summary>
    public event Action<AppSettings>? SettingsChanged;

    /// <summary>Novo estado publicado. Assinantes em outras threads devem despachar para a própria thread.</summary>
    public event Action<ClockFrameState>? FrameChanged;

    /// <summary>F2-41: aviso do Windows (título, texto). Pode vir de qualquer thread.</summary>
    public event Action<string, string>? NotificationRequested;

    /// <summary>Passo 1 do fluxo principal: carrega settings e publica o relógio sem efeito.</summary>
    public void Start()
    {
        var settings = _settings.Load();
        _lastMonitor = settings.MonitorDevicePath;
        Republish();
        _log.Info(Component, $"iniciado; preset={settings.PresetId}, wallpapers salvos={settings.Wallpapers.Count}");
        SyncStartWithWindows(settings);

        // Em paralelo, resolve o wallpaper do monitor alvo (fluxo principal, passo 1).
        _depth?.Start();
        _depth?.RequestRefresh("inicialização", force: true);
    }

    /// <summary>F2-02: confere se o wallpaper mudou. <paramref name="force"/> refaz mesmo sem mudança aparente.</summary>
    public void RefreshWallpaper(string reason, bool force = false) => _depth?.RequestRefresh(reason, force);

    /// <summary>F2-51: pede o recorte para a posição atual do relógio.</summary>
    internal void RequestCutout(CutoutKey key) => _depth?.RequestCutout(key);

    /// <summary>F1-42: o valor no registro <c>Run</c> é o que vale; o menu mostra ele.</summary>
    public bool StartWithWindows => StartupRegistration.IsEnabled();

    /// <summary>F1-42: cria/remove o valor no <c>Run</c> e guarda a escolha no settings (F3-51).</summary>
    public void SetStartWithWindows(bool enabled)
    {
        try
        {
            StartupRegistration.Set(enabled);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException)
        {
            _log.Error(Component, $"não foi possível {(enabled ? "ligar" : "desligar")} o início com o Windows", ex);
            return;
        }

        _settings.Update(s => s with { StartWithWindows = enabled });
        _log.Info(Component, $"iniciar com o Windows: {(enabled ? "ligado" : "desligado")}");
    }

    /// <summary>F3-30: preset em uso no wallpaper atual (o próprio dele ou o global).</summary>
    public string CurrentPresetId => Frame.PresetId;

    /// <summary>
    /// F3-32: preset do wallpaper atual. Antes de o wallpaper ser resolvido (sem hash), muda o global,
    /// que vale para os wallpapers sem preset próprio.
    /// </summary>
    public void SetPreset(string presetId)
    {
        var id = Core.Clock.ClockPresets.Get(presetId).Id;
        var hash = Frame.WallpaperHash;
        if (hash is null)
        {
            TryUpdate($"preset global {id}", s => s with { PresetId = id });
            return;
        }

        TryUpdate($"preset de {hash[..Math.Min(12, hash.Length)]}: {id}", s => s.WithWallpaperPreset(hash, id));
    }

    /// <summary>F3-33: cor do texto global.</summary>
    public void SetTextColor(TextColorMode mode) => TryUpdate($"cor do texto {mode}", s => s with { TextColor = mode });

    /// <summary>F3-41: monitor alvo pelo device path (<c>null</c> = principal).</summary>
    public void SetMonitor(string? devicePath) =>
        TryUpdate($"monitor {devicePath ?? "principal"}", s => s with { MonitorDevicePath = string.IsNullOrEmpty(devicePath) ? null : devicePath });

    /// <summary>F3-20: posição (relativa ao monitor, 0..1) e escala escolhidas no Modo Edição.</summary>
    public bool SavePosition(string hash, double x, double y, double scale) =>
        TryUpdate($"posição de {hash[..Math.Min(12, hash.Length)]}: ({x:F4}, {y:F4}), escala {scale:F2}",
            s => s.WithUserPosition(hash, x, y, scale));

    /// <summary>Mostra um aviso do Windows pela bandeja (pode ser chamado de qualquer thread).</summary>
    public void Notify(string title, string text) => NotificationRequested?.Invoke(title, text);

    /// <summary>F3-50: apaga o cache de máscaras e recalcula o wallpaper atual.</summary>
    public void ClearMaskCache(Action<int>? done = null)
    {
        if (_depth is null)
        {
            done?.Invoke(0);
            return;
        }

        _depth.RequestClearCache(done);
    }

    private bool TryUpdate(string what, Func<AppSettings, AppSettings> change)
    {
        try
        {
            _settings.Update(change);
            _log.Info(Component, $"configuração: {what}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(Component, $"não foi possível gravar a configuração ({what})", ex);
            return false;
        }
    }

    // O registro só muda por ação do usuário (menu). Na inicialização, o settings passa a refletir o
    // registro, para não registrar sozinho um exe de desenvolvimento ou de uma pasta antiga.
    private void SyncStartWithWindows(AppSettings settings)
    {
        var registered = StartWithWindows;
        if (settings.StartWithWindows != registered)
        {
            _settings.Update(s => s with { StartWithWindows = registered });
        }
    }

    private void OnSettingsChanged(AppSettings settings)
    {
        // F3-42: outro monitor → resolve o wallpaper dele (e a posição salva para o hash dele).
        var monitorChanged = !string.Equals(Interlocked.Exchange(ref _lastMonitor, settings.MonitorDevicePath),
            settings.MonitorDevicePath, StringComparison.OrdinalIgnoreCase);
        Republish();
        if (monitorChanged)
        {
            RefreshWallpaper("monitor alvo mudou");
        }

        SettingsChanged?.Invoke(settings);
    }

    private void OnDepthChanged(DepthState state)
    {
        lock (_gate)
        {
            _depthState = state;
            if (_cutout is not null && (state.Status != DepthStatus.Active || _cutout.Key.Hash != state.Hash))
            {
                _cutout = null;
            }
        }

        Republish();
    }

    private void OnCutoutReady(Cutout cutout)
    {
        lock (_gate)
        {
            if (_depthState.Status != DepthStatus.Active || _depthState.Hash != cutout.Key.Hash)
            {
                return;
            }

            _cutout = cutout;
        }

        Republish();
    }

    private void OnDepthNotice(DepthOffReason reason) =>
        NotificationRequested?.Invoke("DepthClockWin", $"Profundidade desativada neste wallpaper: {reason.Describe()}");

    // O estado é recomposto do zero (settings + profundidade + recorte) a cada mudança, sob trava,
    // porque settings e profundidade chegam de threads diferentes.
    private void Republish()
    {
        ClockFrameState state;
        lock (_gate)
        {
            state = ClockFrameState.From(_settings.Current, _depthState.Hash) with
            {
                Depth = _depthState,
                Cutout = _cutout,
            };
            Interlocked.Exchange(ref _frame, state);
        }

        FrameChanged?.Invoke(state);
    }
}
