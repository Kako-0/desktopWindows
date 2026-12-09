using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;

namespace DepthClockWin.Core.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private static readonly DateTime FixedNow = new(2026, 12, 9, 18, 30, 5);
    private readonly TempDir _dir = new();
    private readonly RecordingLog _log = new();

    private string SettingsPath => _dir.File("settings.json");

    private SettingsStore NewStore() => new(SettingsPath, _log, () => FixedNow);

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Load_SemArquivo_RetornaPadroes()
    {
        var settings = NewStore().Load();

        Assert.Equal(AppSettings.Defaults, settings);
        Assert.Equal("ios-bold", settings.PresetId);
        Assert.Equal(TextColorMode.Auto, settings.TextColor);
        Assert.True(settings.StartWithWindows);
        Assert.Null(settings.MonitorDevicePath);
        Assert.False(File.Exists(SettingsPath));
    }

    [Fact]
    public void Update_GravaERecarrega()
    {
        var store = NewStore();
        store.Load();
        store.Update(s => s with
        {
            PresetId = "outro",
            TextColor = TextColorMode.Dark,
            MonitorDevicePath = @"\\?\DISPLAY#X",
            Wallpapers = s.Wallpapers.SetItem("abc", new WallpaperSettings
            {
                X = 0.12, Y = 0.08, Scale = 1.5, Source = PositionSource.User, DepthNoticeShown = true,
            }),
        });

        var reloaded = NewStore().Load();

        Assert.Equal("outro", reloaded.PresetId);
        Assert.Equal(TextColorMode.Dark, reloaded.TextColor);
        Assert.Equal(@"\\?\DISPLAY#X", reloaded.MonitorDevicePath);
        var wp = Assert.Single(reloaded.Wallpapers);
        Assert.Equal("abc", wp.Key);
        Assert.Equal(new WallpaperSettings { X = 0.12, Y = 0.08, Scale = 1.5, Source = PositionSource.User, DepthNoticeShown = true }, wp.Value);
    }

    [Fact]
    public void Update_UsaFormatoDaSpec_CamelCaseEEnumsMinusculos()
    {
        var store = NewStore();
        store.Update(s => s with
        {
            Wallpapers = s.Wallpapers.SetItem("h", new WallpaperSettings { Source = PositionSource.Suggested }),
        });

        var json = File.ReadAllText(SettingsPath);

        Assert.Contains("\"schemaVersion\": 1", json);
        Assert.Contains("\"textColor\": \"auto\"", json);
        Assert.Contains("\"source\": \"suggested\"", json);
        Assert.Contains("\"depthNoticeShown\": false", json);
        Assert.DoesNotContain("monitorDevicePath", json); // ausente = monitor principal
    }

    [Fact]
    public void Update_NaoDeixaArquivoTemporario()
    {
        var store = NewStore();
        store.Update(s => s with { PresetId = "a" });
        store.Update(s => s with { PresetId = "b" });

        Assert.False(File.Exists(SettingsPath + ".tmp"));
        Assert.Equal("b", NewStore().Load().PresetId);
    }

    [Fact]
    public void Update_DisparaChangedComNovoEstado()
    {
        var store = NewStore();
        AppSettings? received = null;
        store.Changed += s => received = s;

        var updated = store.Update(s => s with { StartWithWindows = false });

        Assert.Same(updated, received);
        Assert.Same(updated, store.Current);
    }

    [Theory]
    [InlineData("{ isso não é json")]
    [InlineData("null")]
    [InlineData("""{ "schemaVersion": 99 }""")]
    [InlineData("""{ "schemaVersion": 1, "textColor": "roxo" }""")]
    public void Load_ArquivoCorrompido_MoveParaBadEUsaPadroes(string content)
    {
        File.WriteAllText(SettingsPath, content);

        var settings = NewStore().Load();

        Assert.Equal(AppSettings.Defaults, settings);
        Assert.False(File.Exists(SettingsPath));
        var bad = _dir.File("settings.json.bad-20261209-183005");
        Assert.True(File.Exists(bad));
        Assert.Equal(content, File.ReadAllText(bad));
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warn && e.Component == "Settings");
    }

    [Fact]
    public void Load_AceitaComentariosEVirgulaFinal()
    {
        File.WriteAllText(SettingsPath, """
            {
              "schemaVersion": 1,
              "presetId": "ios-bold", // comentário
              "textColor": "light",
            }
            """);

        Assert.Equal(TextColorMode.Light, NewStore().Load().TextColor);
    }

    [Fact]
    public void Load_DescartaEntradasDeWallpaperInvalidas()
    {
        File.WriteAllText(SettingsPath, """
            {
              "schemaVersion": 1,
              "wallpapers": {
                "ok":        { "x": 0.5, "y": 0.5, "scale": 1.0, "source": "user" },
                "foraDaTela": { "x": 1.5, "y": 0.5, "scale": 1.0 },
                "semEscala": { "x": 0.1, "y": 0.1, "scale": 0 }
              }
            }
            """);

        var settings = NewStore().Load();

        Assert.Equal(["ok"], settings.Wallpapers.Keys);
        Assert.Equal(2, _log.Entries.Count(e => e.Level == LogLevel.Warn));
        Assert.True(File.Exists(SettingsPath)); // não é corrupção do arquivo todo
    }

    [Fact]
    public void Load_WallpapersNulo_ViraVazio()
    {
        File.WriteAllText(SettingsPath, """{ "schemaVersion": 1, "wallpapers": null, "presetId": "" }""");

        var settings = NewStore().Load();

        Assert.Empty(settings.Wallpapers);
        Assert.Equal(AppSettings.DefaultPresetId, settings.PresetId);
    }

    [Fact]
    public void Update_CriaDiretorioSeNaoExistir()
    {
        var path = Path.Combine(_dir.Path, "sub", "settings.json");
        new SettingsStore(path, NullLog.Instance).Update(s => s);

        Assert.True(File.Exists(path));
    }
}
