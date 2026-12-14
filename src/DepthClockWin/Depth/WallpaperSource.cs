using System.Runtime.InteropServices;
using System.Security.Cryptography;
using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Depth;
using DepthClockWin.Native;

namespace DepthClockWin.Depth;

/// <summary>
/// Estado do wallpaper do monitor alvo num instante (F2-01, F2-02). Dois snapshots iguais significam
/// "nada mudou" na verificação periódica: mesmo arquivo (data + tamanho), modo de ajuste e monitor.
/// <see cref="Path"/> é o arquivo que o app lê; com a cópia do Windows em uso (F2-06), o original
/// ausente fica em <see cref="MissingOriginal"/>.
/// </summary>
internal sealed record WallpaperSnapshot(
    string? MonitorId,
    int MonitorWidth,
    int MonitorHeight,
    string Path,
    DesktopWallpaperPosition Position,
    DateTime LastWriteUtc,
    long Length,
    string? MissingOriginal = null)
{
    public bool FileExists => Length >= 0;
}

/// <summary>Consulta o <c>IDesktopWallpaper</c>. Chamar só em threads de background (COM fora de processo).</summary>
internal static class WallpaperSource
{
    /// <summary>
    /// F2-01/F3-42: caminho e modo de ajuste do monitor alvo (<paramref name="targetDevicePath"/>; se não
    /// estiver conectado, o principal — F3-41).
    /// </summary>
    public static WallpaperSnapshot Resolve(string? targetDevicePath)
    {
        var target = DisplayMonitors.ResolveTarget(DisplayMonitors.Enumerate(), targetDevicePath).Info.Rect;
        var wallpaper = DesktopWallpaper.Create();
        try
        {
            var monitorId = FindMonitorId(wallpaper, target);
            var path = wallpaper.GetWallpaper(monitorId) ?? "";
            var position = wallpaper.GetPosition();

            var info = path.Length > 0 ? new FileInfo(path) : null;
            if (info is { Exists: true })
            {
                return new WallpaperSnapshot(monitorId, target.Width, target.Height, path, position, info.LastWriteTimeUtc, info.Length);
            }

            // F2-06: o original sumiu, mas o desktop continua mostrando a cópia do Windows.
            if (TranscodedCopyOf(path) is { } copy)
            {
                return new WallpaperSnapshot(monitorId, target.Width, target.Height, copy.FullName, position,
                    copy.LastWriteTimeUtc, copy.Length, MissingOriginal: path);
            }

            return new WallpaperSnapshot(monitorId, target.Width, target.Height, path, position, default, -1);
        }
        finally
        {
            Marshal.ReleaseComObject(wallpaper);
        }
    }

    /// <summary>
    /// F2-06: <c>Themes\TranscodedWallpaper</c>, se o <c>TranscodedImageCache</c> do registro disser que ela é
    /// a cópia de <paramref name="originalPath"/>; senão <c>null</c>.
    /// </summary>
    private static FileInfo? TranscodedCopyOf(string originalPath)
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop");
            if (!TranscodedWallpaper.Matches(key?.GetValue("TranscodedImageCache") as byte[], originalPath))
            {
                return null;
            }

            var copy = new FileInfo(System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper"));
            return copy is { Exists: true, Length: > 0 } ? copy : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return null;
        }
    }

    /// <summary>F2-03: SHA-256 do conteúdo do arquivo, em hexadecimal minúsculo.</summary>
    public static string Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    // O IDesktopWallpaper identifica monitores pelo device path; casa pelo retângulo (pixels físicos).
    private static string? FindMonitorId(IDesktopWallpaper wallpaper, PixelRect target)
    {
        string? first = null;
        var count = wallpaper.GetMonitorDevicePathCount();
        for (uint i = 0; i < count; i++)
        {
            string id;
            Rect rect;
            try
            {
                id = wallpaper.GetMonitorDevicePathAt(i);
                rect = wallpaper.GetMonitorRECT(id); // falha para monitores desconectados
            }
            catch (COMException)
            {
                continue;
            }

            first ??= id;
            if (Win32.ToPixelRect(rect) == target)
            {
                return id;
            }
        }

        return first;
    }
}
