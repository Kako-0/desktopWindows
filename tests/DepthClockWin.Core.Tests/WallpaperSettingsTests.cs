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
