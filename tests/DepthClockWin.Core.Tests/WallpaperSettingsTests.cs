using DepthClockWin.Core.Settings;

namespace DepthClockWin.Core.Tests;

public sealed class WallpaperSettingsTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void EntradaSoComAviso_NaoTemPosicaoESobreviveAoRecarregar()
    {
        var path = _dir.File("settings.json");
        var store = new SettingsStore(path, new RecordingLog());
        store.Load();
        store.Update(s => s with { Wallpapers = s.Wallpapers.SetItem("ab12", new WallpaperSettings { DepthNoticeShown = true }) });

        var json = File.ReadAllText(path);
        Assert.DoesNotContain("\"x\"", json);
        Assert.DoesNotContain("hasPosition", json);

        var reloaded = new SettingsStore(path, new RecordingLog()).Load().Wallpapers["ab12"];
        Assert.True(reloaded.DepthNoticeShown);
        Assert.False(reloaded.HasPosition);
    }
}

public sealed class UserPositionTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void WithUserPosition_GravaPosicaoEscalaEFonte_MantemAviso() // F3-20
    {
        var path = _dir.File("settings.json");
        var store = new SettingsStore(path, new RecordingLog());
        store.Load();
        store.Update(s => s with { Wallpapers = s.Wallpapers.SetItem("ab12", new WallpaperSettings { DepthNoticeShown = true }) });

        store.Update(s => s.WithUserPosition("ab12", 0.125, 0.5, 1.35));
        store.Update(s => s.WithUserPosition("cd34", 0.9, 0.1, 0.5));

        var reloaded = new SettingsStore(path, new RecordingLog()).Load();
        var a = reloaded.Wallpapers["ab12"];
        Assert.Equal((0.125, 0.5, 1.35, PositionSource.User), (a.X, a.Y, a.Scale, a.Source));
        Assert.True(a.DepthNoticeShown);
        Assert.True(a.HasPosition);
        Assert.Equal((0.9, 0.1), (reloaded.Wallpapers["cd34"].X, reloaded.Wallpapers["cd34"].Y));
        Assert.Contains("\"source\": \"user\"", File.ReadAllText(path));
    }

    [Fact]
    public void PresetCorEMonitor_SobrevivemAoRecarregar() // F3-32, F3-33, F3-41
    {
        var path = _dir.File("settings.json");
        var store = new SettingsStore(path, new RecordingLog());
        store.Load();
        store.Update(s => s with { PresetId = "stacked", TextColor = TextColorMode.Dark, MonitorDevicePath = @"\\?\DISPLAY#DEL#1" });

        var reloaded = new SettingsStore(path, new RecordingLog()).Load();
        Assert.Equal(("stacked", TextColorMode.Dark, @"\\?\DISPLAY#DEL#1"), (reloaded.PresetId, reloaded.TextColor, reloaded.MonitorDevicePath));
    }

    [Fact]
    public void PresetPorWallpaper_SobreviveAoRecarregarECaiNoGlobal() // F3-32
    {
        var path = _dir.File("settings.json");
        var store = new SettingsStore(path, new RecordingLog());
        store.Load();
        store.Update(s => s.WithUserPosition("ab12", 0.1, 0.2, 1.5));
        store.Update(s => s.WithWallpaperPreset("ab12", "compact"));
        store.Update(s => s.WithWallpaperPreset("cd34", "stacked"));

        var reloaded = new SettingsStore(path, new RecordingLog()).Load();
        Assert.Equal("compact", reloaded.PresetFor("ab12"));
        Assert.Equal("stacked", reloaded.PresetFor("cd34"));
        Assert.Equal(AppSettings.DefaultPresetId, reloaded.PresetFor("ef56"));
        Assert.Equal(AppSettings.DefaultPresetId, reloaded.PresetFor(null));
        var a = reloaded.Wallpapers["ab12"];
        Assert.Equal((0.1, 0.2, 1.5), (a.X!.Value, a.Y!.Value, a.Scale));
        Assert.False(reloaded.Wallpapers["cd34"].HasPosition);
    }
}
