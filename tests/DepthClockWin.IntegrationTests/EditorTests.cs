using static DepthClockWin.IntegrationTests.TestNative;

namespace DepthClockWin.IntegrationTests;

/// <summary>
/// Modo Edição (specs/04-fase3-edicao.md): janela separada (F3-02), relógio ancorado oculto enquanto
/// edita (F3-03) e Esc descarta (critério 3). Não salva nada: o settings.json do usuário não muda.
/// </summary>
[Collection(AppCollection.Name)]
public sealed class EditorTests(AppFixture app)
{
    [Fact]
    public void F3_02_F3_03_EditorSeparado_OcultaORelogio_EscFecha()
    {
        Assert.SkipUnless(app.Enabled, "defina DEPTHCLOCK_INTEGRATION=1 para rodar no Windows real");
        var overlay = app.FindOverlay();
        Assert.NotEqual(0, overlay);
        Assert.True(GetWindowRect(overlay, out var before));
        var settings = SettingsSnapshot();

        Assert.True(PostMessage(app.FindHost(), AppFixture.WmAppOpenEditor, 0, 0));
        Assert.True(Wait.Until(() => app.FindEditor() != 0 && IsWindowVisible(app.FindEditor()), TimeSpan.FromSeconds(5)), "o editor não abriu");
        var editor = app.FindEditor();
        try
        {
            // F3-02: top-level (não é filha do Explorer), popup layered e topmost, cobrindo o monitor do relógio.
            Assert.Equal(0, GetParent(editor));
            var style = (long)GetWindowLongPtr(editor, GWL_STYLE);
            var ex = (long)GetWindowLongPtr(editor, GWL_EXSTYLE);
            Assert.True((style & WS_POPUP) != 0, "WS_POPUP");
            Assert.True((style & WS_CHILD) == 0, "não pode ser WS_CHILD");
            Assert.Equal(WS_EX_LAYERED | WS_EX_TOPMOST, ex & (WS_EX_LAYERED | WS_EX_TOPMOST));
            Assert.True(GetWindowRect(editor, out var area));
            Assert.True(area.Left <= before.Left && area.Top <= before.Top && area.Right >= before.Right && area.Bottom >= before.Bottom,
                "o editor deve cobrir o monitor onde o relógio está");

            // F3-03: a janela ancorada fica oculta.
            Assert.True(Wait.Until(() => !IsWindowVisible(overlay), TimeSpan.FromSeconds(2)), "o relógio ancorado continuou visível");

            // Setas mexem na prévia; Esc descarta (critério 3).
            PostMessage(editor, WM_KEYDOWN, VK_RIGHT, 0);
            PostMessage(editor, WM_KEYDOWN, VK_ESCAPE, 0);
            Assert.True(Wait.Until(() => app.FindEditor() == 0, TimeSpan.FromSeconds(3)), "Esc não fechou o editor");
        }
        finally
        {
            if (app.FindEditor() is var open and not 0)
            {
                PostMessage(open, WM_KEYDOWN, VK_ESCAPE, 0);
            }
        }

        Assert.True(Wait.Until(() => IsWindowVisible(app.FindOverlay()), TimeSpan.FromSeconds(3)), "o relógio não voltou");
        Assert.True(GetWindowRect(app.FindOverlay(), out var after));
        Assert.Equal((before.Left, before.Top, before.Width, before.Height), (after.Left, after.Top, after.Width, after.Height));
        Assert.Equal(settings, SettingsSnapshot());

        var log = AnchorTests.LogLinesSince(app.StartedAt);
        Assert.Contains(log, l => l.Contains("[Editor] Esc;", StringComparison.Ordinal));
        Assert.DoesNotContain(log, l => l.Contains("[Editor]", StringComparison.Ordinal) && l.Contains("ERROR", StringComparison.Ordinal));
    }

    private static string? SettingsSnapshot()
    {
        var file = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DepthClockWin", "settings.json");
        return File.Exists(file) ? File.ReadAllText(file) : null;
    }
}
