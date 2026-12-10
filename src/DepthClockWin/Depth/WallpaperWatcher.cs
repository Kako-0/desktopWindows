using DepthClockWin.Core.Logging;

namespace DepthClockWin.Depth;

/// <summary>
/// F2-02: aviso rápido de troca de wallpaper. O Windows 11 nem sempre manda
/// <c>WM_SETTINGCHANGE</c>/<c>SPI_SETDESKWALLPAPER</c> (o app Configurações troca pelo
/// <c>IDesktopWallpaper</c> sem broadcast), mas o Explorer sempre grava em
/// <c>%APPDATA%\Microsoft\Windows\Themes</c> (<c>slideshow.ini</c>, <c>TranscodedWallpaper*</c>).
/// Uma rajada de gravações vira um único <see cref="Changed"/> depois de <see cref="Debounce"/>;
/// um segundo aviso sai depois de <see cref="Confirm"/>, porque o Explorer termina de aplicar depois.
/// </summary>
internal sealed class WallpaperWatcher : IDisposable
{
    private const string Component = "Depth";

    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Confirm = TimeSpan.FromSeconds(2);

    private readonly ILog _log;
    private readonly Action<string> _changed;
    private readonly Lock _gate = new();
    private FileSystemWatcher? _watcher;
    private Timer? _timer;
    private bool _confirmPending;
    private bool _disposed;

    /// <param name="changed">Recebe o motivo; chamado numa thread do pool.</param>
    public WallpaperWatcher(ILog log, Action<string> changed)
    {
        _log = log;
        _changed = changed;
    }

    public void Start()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes");
        if (!Directory.Exists(folder))
        {
            _log.Warn(Component, $"pasta de temas não encontrada ({folder}); troca de wallpaper só é vista a cada minuto");
            return;
        }

        try
        {
            _timer = new Timer(OnTimer);
            _watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                InternalBufferSize = 16 * 1024,
            };
            _watcher.Changed += OnFileEvent;
            _watcher.Created += OnFileEvent;
            _watcher.Renamed += OnFileEvent;
            _watcher.Error += (_, e) =>
            {
                _log.Warn(Component, "observador da pasta de temas perdeu eventos", e.GetException());
                Schedule(); // na dúvida, confere
            };
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            _log.Warn(Component, "não foi possível observar a pasta de temas; troca de wallpaper só é vista a cada minuto", ex);
            _watcher?.Dispose();
            _watcher = null;
        }
    }

    private void OnFileEvent(object sender, FileSystemEventArgs e) => Schedule();

    private void Schedule()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _confirmPending = true;
            _timer?.Change(Debounce, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnTimer(object? state)
    {
        bool confirm;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            confirm = !_confirmPending;
            if (_confirmPending)
            {
                _confirmPending = false;
                _timer?.Change(Confirm, Timeout.InfiniteTimeSpan);
            }
        }

        _changed(confirm ? "pasta de temas mudou (confirmação)" : "pasta de temas mudou");
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }

        _watcher?.Dispose();
        _timer?.Dispose();
    }
}
