using System.Runtime.InteropServices;
using DepthClockWin.Core.Clock;
using DepthClockWin.Overlay;

namespace DepthClockWin.Native;

/// <summary>
/// Monitor conectado (F3-40): device path (chave salva no settings, F3-41), nome amigável do EDID e
/// geometria. <see cref="Label"/> é o texto do menu: "DELL U2723QE (3840×2160)".
/// </summary>
internal sealed record DisplayMonitor(string DevicePath, string FriendlyName, MonitorInfo Info, bool IsPrimary)
{
    public string Label => $"{FriendlyName} ({Info.Rect.Width}×{Info.Rect.Height})";

    public bool Matches(string? devicePath) =>
        devicePath is not null && string.Equals(DevicePath, devicePath, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Lista os monitores ativos. O device path e o nome vêm do <c>QueryDisplayConfig</c> (mesmo formato
/// <c>\\?\DISPLAY#...</c> do <c>IDesktopWallpaper</c>); a geometria vem do <c>HMONITOR</c> casado pelo
/// nome GDI da origem (<c>\\.\DISPLAY1</c>). Pode ser chamado de qualquer thread.
/// </summary>
internal static class DisplayMonitors
{
    /// <summary>Monitores conectados; o principal primeiro. Nunca vazio: sem dados, devolve só o principal.</summary>
    public static IReadOnlyList<DisplayMonitor> Enumerate()
    {
        var byGdiName = EnumerateHandles();
        var result = new List<DisplayMonitor>();
        try
        {
            foreach (var (gdiName, devicePath, friendlyName) in QueryTargets())
            {
                if (!byGdiName.TryGetValue(gdiName, out var handle) || result.Any(m => m.Matches(devicePath)))
                {
                    continue;
                }

                var info = MonitorInfo.From(handle);
                var name = string.IsNullOrWhiteSpace(friendlyName) ? $"Monitor {result.Count + 1}" : friendlyName;
                result.Add(new DisplayMonitor(devicePath, name, info, IsPrimary(handle)));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ExternalException)
        {
            result.Clear();
        }

        if (result.Count == 0)
        {
            // Sem QueryDisplayConfig (sessão remota, driver básico): só o principal, sem device path.
            var primary = MonitorInfo.Primary();
            result.Add(new DisplayMonitor("", "Monitor principal", primary, true));
        }

        return result.OrderByDescending(m => m.IsPrimary).ThenBy(m => m.Info.Rect.X).ThenBy(m => m.Info.Rect.Y).ToList();
    }

    /// <summary>
    /// F3-41: o monitor escolhido, se estiver conectado; senão o principal. A escolha salva não é apagada.
    /// </summary>
    public static DisplayMonitor ResolveTarget(IReadOnlyList<DisplayMonitor> monitors, string? devicePath) =>
        monitors.FirstOrDefault(m => m.Matches(devicePath))
        ?? monitors.FirstOrDefault(m => m.IsPrimary)
        ?? monitors[0];

    private static unsafe List<(string GdiName, string DevicePath, string FriendlyName)> QueryTargets()
    {
        var targets = new List<(string, string, string)>();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (Win32.GetDisplayConfigBufferSizes(Win32.QDC_ONLY_ACTIVE_PATHS, out var pathCount, out var modeCount) != 0)
            {
                return targets;
            }

            var paths = new DISPLAYCONFIG_PATH_INFO[pathCount];
            var modes = new DISPLAYCONFIG_MODE_INFO[modeCount];
            int status;
            fixed (DISPLAYCONFIG_PATH_INFO* p = paths)
            fixed (DISPLAYCONFIG_MODE_INFO* m = modes)
            {
                status = Win32.QueryDisplayConfig(Win32.QDC_ONLY_ACTIVE_PATHS, ref pathCount, p, ref modeCount, m, 0);
            }

            const int ErrorInsufficientBuffer = 122;
            if (status == ErrorInsufficientBuffer)
            {
                continue; // a topologia mudou entre as duas chamadas
            }

            if (status != 0)
            {
                return targets;
            }

            for (var i = 0; i < pathCount; i++)
            {
                var source = new DISPLAYCONFIG_SOURCE_DEVICE_NAME();
                source.Header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    Type = Win32.DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME,
                    Size = Win32.SizeOf<DISPLAYCONFIG_SOURCE_DEVICE_NAME>(),
                    AdapterId = paths[i].SourceInfo.AdapterId,
                    Id = paths[i].SourceInfo.Id,
                };
                var target = new DISPLAYCONFIG_TARGET_DEVICE_NAME();
                target.Header = new DISPLAYCONFIG_DEVICE_INFO_HEADER
                {
                    Type = Win32.DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME,
                    Size = Win32.SizeOf<DISPLAYCONFIG_TARGET_DEVICE_NAME>(),
                    AdapterId = paths[i].TargetInfo.AdapterId,
                    Id = paths[i].TargetInfo.Id,
                };

                if (Win32.DisplayConfigGetDeviceInfo(&source.Header) != 0 || Win32.DisplayConfigGetDeviceInfo(&target.Header) != 0)
                {
                    continue;
                }

                var name = Win32.ReadFixed(target.MonitorFriendlyDeviceName, 64).Trim();
                if (name.Length == 0 && IsInternal(target.OutputTechnology))
                {
                    name = "Tela integrada"; // painéis de notebook costumam vir sem nome no EDID
                }

                targets.Add((Win32.ReadFixed(source.ViewGdiDeviceName, 32), Win32.ReadFixed(target.MonitorDevicePath, 128), name));
            }

            return targets;
        }

        return targets;
    }

    // DISPLAYCONFIG_VIDEO_OUTPUT_TECHNOLOGY: LVDS (6), DisplayPort embutido (11), UDI embutido (13), INTERNAL.
    private static bool IsInternal(uint technology) => technology is 6 or 11 or 13 or 0x80000000;

    private static unsafe Dictionary<string, nint> EnumerateHandles()
    {
        var handles = new List<nint>();
        var gc = GCHandle.Alloc(handles);
        try
        {
            Win32.EnumDisplayMonitors(0, 0, &OnMonitor, GCHandle.ToIntPtr(gc));
        }
        finally
        {
            gc.Free();
        }

        var byName = new Dictionary<string, nint>(StringComparer.OrdinalIgnoreCase);
        foreach (var handle in handles)
        {
            var info = new MONITORINFOEXW { CbSize = Win32.SizeOf<MONITORINFOEXW>() };
            if (Win32.GetMonitorInfoEx(handle, ref info))
            {
                byName[Win32.ReadFixed(info.SzDevice, 32)] = handle;
            }
        }

        return byName;
    }

    private static bool IsPrimary(nint handle)
    {
        var info = new MONITORINFOEXW { CbSize = Win32.SizeOf<MONITORINFOEXW>() };
        return Win32.GetMonitorInfoEx(handle, ref info) && (info.DwFlags & Win32.MONITORINFOF_PRIMARY) != 0;
    }

    [UnmanagedCallersOnly]
    private static unsafe int OnMonitor(nint monitor, nint hdc, Rect* rect, nint data)
    {
        if (GCHandle.FromIntPtr(data).Target is List<nint> list)
        {
            list.Add(monitor);
        }

        return 1;
    }
}
