using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;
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
    private ClockFrameState _frame = new();

    public AppController(SettingsStore settings, ILog log)
    {
        _settings = settings;
        _log = log;
        _settings.Changed += OnSettingsChanged;
    }

    public ClockFrameState Frame => Volatile.Read(ref _frame);

    /// <summary>Novo estado publicado. Assinantes em outras threads devem despachar para a própria thread.</summary>
    public event Action<ClockFrameState>? FrameChanged;

    /// <summary>Passo 1 do fluxo principal: carrega settings e publica o relógio sem efeito.</summary>
    public void Start()
    {
        var settings = _settings.Load();
        Publish(ClockFrameState.From(settings, wallpaperHash: null));
        _log.Info(Component, $"iniciado; preset={settings.PresetId}, wallpapers salvos={settings.Wallpapers.Count}");
        SyncStartWithWindows(settings);
    }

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

    private void OnSettingsChanged(AppSettings settings) =>
        Publish(ClockFrameState.From(settings, Frame.WallpaperHash));

    private void Publish(ClockFrameState state)
    {
        Interlocked.Exchange(ref _frame, state);
        FrameChanged?.Invoke(state);
    }
}
