using System.Text;

namespace DepthClockWin.Core.Depth;

/// <summary>
/// F2-06: a cópia do wallpaper que o Windows guarda em <c>Themes\TranscodedWallpaper</c> só serve se o
/// valor <c>TranscodedImageCache</c> do registro apontar para o mesmo arquivo original.
/// </summary>
public static class TranscodedWallpaper
{
    /// <summary>O caminho do original começa no byte 24 (antes: versão, tamanho, largura, altura e data).</summary>
    public const int PathOffset = 24;

    /// <summary>Caminho do original gravado em <c>TranscodedImageCache</c>, ou <c>null</c> se o valor for inválido.</summary>
    public static string? SourcePath(byte[]? cache)
    {
        if (cache is null || cache.Length < PathOffset + 2)
        {
            return null;
        }

        var text = Encoding.Unicode.GetString(cache, PathOffset, (cache.Length - PathOffset) & ~1);
        var end = text.IndexOf('\0', StringComparison.Ordinal);
        var path = (end >= 0 ? text[..end] : text).Trim();
        return path.Length > 0 ? path : null;
    }

    /// <summary>A cópia é do wallpaper em <paramref name="wallpaperPath"/>?</summary>
    public static bool Matches(byte[]? cache, string? wallpaperPath) =>
        !string.IsNullOrWhiteSpace(wallpaperPath)
        && SourcePath(cache) is { } source
        && string.Equals(source, wallpaperPath.Trim(), StringComparison.OrdinalIgnoreCase);
}
