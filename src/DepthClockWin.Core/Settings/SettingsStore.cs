using System.Globalization;
using System.Text.Json;
using DepthClockWin.Core.Logging;

namespace DepthClockWin.Core.Settings;

/// <summary>
/// Fonte única das configurações (spec 01; F3-51). Lê e grava <c>settings.json</c>:
/// <list type="bullet">
///   <item>gravação atômica: escreve em <c>settings.json.tmp</c> e renomeia;</item>
///   <item>arquivo corrompido: renomeia para <c>settings.json.bad-&lt;data&gt;</c> e começa com padrões (NF-13);</item>
///   <item>entradas de wallpaper inválidas são descartadas com aviso no log.</item>
/// </list>
/// Thread-safe. O estado é imutável e trocado por referência.
/// </summary>
public sealed class SettingsStore
{
    private const string Component = "Settings";

    private readonly string _path;
    private readonly ILog _log;
    private readonly Func<DateTime> _now;
    private readonly Lock _gate = new();
    private AppSettings _current = AppSettings.Defaults;

    public SettingsStore(string path, ILog log, Func<DateTime>? now = null)
    {
        _path = path;
        _log = log;
        _now = now ?? (() => DateTime.Now);
    }

    public AppSettings Current => Volatile.Read(ref _current);

    /// <summary>Disparado depois de cada gravação bem-sucedida, com o novo estado.</summary>
    public event Action<AppSettings>? Changed;

    /// <summary>Carrega do disco. Nunca lança por conteúdo inválido: cai nos padrões.</summary>
    public AppSettings Load()
    {
        lock (_gate)
        {
            var loaded = ReadFromDisk();
            Volatile.Write(ref _current, loaded);
            return loaded;
        }
    }

    /// <summary>Aplica <paramref name="change"/> ao estado atual e grava de forma atômica.</summary>
    public AppSettings Update(Func<AppSettings, AppSettings> change)
    {
        AppSettings updated;
        lock (_gate)
        {
            updated = change(_current);
            WriteAtomically(updated);
            Volatile.Write(ref _current, updated);
        }

        Changed?.Invoke(updated);
        return updated;
    }

    private AppSettings ReadFromDisk()
    {
        if (!File.Exists(_path))
        {
            _log.Info(Component, "settings.json não existe; usando padrões");
            return AppSettings.Defaults;
        }

        AppSettings? parsed;
        try
        {
            using var stream = File.OpenRead(_path);
            parsed = JsonSerializer.Deserialize(stream, SettingsJsonContext.Default.AppSettings);
        }
        catch (JsonException ex)
        {
            return Quarantine("JSON inválido", ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(Component, "não foi possível ler settings.json; usando padrões", ex);
            return AppSettings.Defaults;
        }

        if (parsed is null)
        {
            return Quarantine("conteúdo vazio (null)");
        }

        if (parsed.SchemaVersion != AppSettings.CurrentSchemaVersion)
        {
            return Quarantine($"schemaVersion {parsed.SchemaVersion} não suportada");
        }

        return Sanitize(parsed);
    }

    private AppSettings Sanitize(AppSettings settings)
    {
        var wallpapers = settings.Wallpapers ?? AppSettings.Defaults.Wallpapers;
        var invalid = wallpapers.Where(kv => kv.Value is null || !kv.Value.IsValid()).Select(kv => kv.Key).ToList();
        foreach (var hash in invalid)
        {
            _log.Warn(Component, $"entrada de wallpaper inválida descartada: {hash}");
        }

        return settings with
        {
            PresetId = string.IsNullOrWhiteSpace(settings.PresetId) ? AppSettings.DefaultPresetId : settings.PresetId,
            Wallpapers = wallpapers.RemoveRange(invalid),
        };
    }

    private AppSettings Quarantine(string reason, Exception? exception = null)
    {
        var stamp = _now().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var badPath = $"{_path}.bad-{stamp}";
        try
        {
            File.Move(_path, badPath, overwrite: true);
            _log.Warn(Component, $"settings.json corrompido ({reason}); movido para {Path.GetFileName(badPath)}; usando padrões", exception);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Error(Component, $"settings.json corrompido ({reason}) e não pôde ser movido; usando padrões", ex);
        }

        return AppSettings.Defaults;
    }

    private void WriteAtomically(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var tmpPath = _path + ".tmp";
        using (var stream = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, settings, SettingsJsonContext.Default.AppSettings);
            stream.Flush(flushToDisk: true);
        }

        File.Move(tmpPath, _path, overwrite: true);
    }
}
