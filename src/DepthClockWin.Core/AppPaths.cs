namespace DepthClockWin.Core;

/// <summary>
/// Caminhos em disco do app (spec 01, "Arquivos em disco").
/// Dados do usuário ficam em %LOCALAPPDATA%\DepthClockWin; a pasta do app é só leitura.
/// </summary>
public sealed class AppPaths
{
    public const string AppName = "DepthClockWin";

    public AppPaths(string dataRoot, string appDirectory)
    {
        DataRoot = dataRoot;
        AppDirectory = appDirectory;
    }

    /// <summary>%LOCALAPPDATA%\DepthClockWin</summary>
    public string DataRoot { get; }

    /// <summary>Pasta do executável (portátil).</summary>
    public string AppDirectory { get; }

    public string SettingsFile => Path.Combine(DataRoot, "settings.json");
    public string CacheDirectory => Path.Combine(DataRoot, "cache");
    public string LogsDirectory => Path.Combine(DataRoot, "logs");
    public string DiagnosticsDirectory => Path.Combine(DataRoot, "diagnostics");
    public string ModelsDirectory => Path.Combine(AppDirectory, "models");

    public string CacheEntryDirectory(string wallpaperHash) => Path.Combine(CacheDirectory, wallpaperHash);

    public static AppPaths Default() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName),
        AppContext.BaseDirectory);
}
