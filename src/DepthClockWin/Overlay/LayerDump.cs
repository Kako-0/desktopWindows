using System.Globalization;
using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Depth;
using DepthClockWin.Depth;

namespace DepthClockWin.Overlay;

/// <summary>
/// Grava as camadas da caixa do relógio para conferência visual (<c>--dump-layers</c>). Ordem de
/// composição da tela (F2-50): wallpaper → hora → recorte → data.
/// </summary>
internal static class LayerDump
{
    public static void Write(string folder, ClockLayout layout, Cutout cutout, byte[] time, byte[] noCutout, byte[] final)
    {
        Directory.CreateDirectory(folder);
        int w = layout.Width, h = layout.Height;

        if (cutout.Wallpaper is { } wallpaper)
        {
            Save(folder, "1-wallpaper.png", w, h, wallpaper);
        }

        Save(folder, "2-hora.png", w, h, time);
        if (cutout.Mask is { } mask)
        {
            using var stream = File.Create(Path.Combine(folder, "3-mascara.png"));
            GrayPng.Write(stream, new GrayMap(w, h, mask));
        }

        Save(folder, "4-recorte.png", w, h, cutout.Pixels);
        Save(folder, "5-relogio.png", w, h, final);

        if (cutout.Wallpaper is { } background)
        {
            Save(folder, "6-na-tela.png", w, h, Over(final, background));
            Save(folder, "7-sem-efeito.png", w, h, Over(noCutout, background));
        }

        var box = cutout.Key.Box;
        File.WriteAllText(Path.Combine(folder, "info.txt"), string.Create(CultureInfo.InvariantCulture,
            $"""
            wallpaper (hash): {cutout.Key.Hash}
            monitor: {cutout.Key.MonitorWidth}x{cutout.Key.MonitorHeight}
            caixa do relógio (relativa ao monitor): x={box.X} y={box.Y} {box.Width}x{box.Height}
            caixa da hora (relativa à caixa): x={layout.TimeBox.X} y={layout.TimeBox.Y} {layout.TimeBox.Width}x{layout.TimeBox.Height}
            preset: {layout.Preset.Id}; px por DIP: {layout.PixelsPerDip:F3}
            1-wallpaper: região do wallpaper sem máscara
            2-hora: só a hora
            3-mascara: alfa da máscara na região (branco = primeiro plano)
            4-recorte: wallpaper × máscara (vai por cima da hora)
            5-relogio: janela do relógio (hora → recorte → data), transparente
            6-na-tela: 5 sobre 1, como aparece no desktop
            7-sem-efeito: mesma cena sem o recorte, para comparar
            """));
    }

    // "src over dst" com src pré-multiplicado e dst opaco.
    private static byte[] Over(byte[] src, byte[] dst)
    {
        var result = new byte[dst.Length];
        for (var i = 0; i < dst.Length; i += 4)
        {
            var inv = 255 - src[i + 3];
            result[i] = (byte)(src[i] + (((dst[i] * inv) + 127) / 255));
            result[i + 1] = (byte)(src[i + 1] + (((dst[i + 1] * inv) + 127) / 255));
            result[i + 2] = (byte)(src[i + 2] + (((dst[i + 2] * inv) + 127) / 255));
            result[i + 3] = 255;
        }

        return result;
    }

    private static void Save(string folder, string name, int width, int height, byte[] bgra)
    {
        using var stream = File.Create(Path.Combine(folder, name));
        GrayPng.WriteBgra(stream, width, height, bgra, premultiplied: true);
    }
}
