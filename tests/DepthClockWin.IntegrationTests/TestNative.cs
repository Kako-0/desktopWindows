using System.Runtime.InteropServices;

namespace DepthClockWin.IntegrationTests;

/// <summary>P/Invoke só dos testes (o app não captura a tela — NF-21).</summary>
internal static partial class TestNative
{
    public const uint GW_HWNDNEXT = 2;
    public const uint GW_CHILD = 5;
    public const uint WM_CLOSE = 0x0010;
    public const int GWL_STYLE = -16;
    public const int GWL_EXSTYLE = -20;
    public const long WS_CHILD = 0x40000000;
    public const long WS_EX_LAYERED = 0x00080000;
    public const long WS_EX_TRANSPARENT = 0x00000020;
    public const long WS_EX_TOOLWINDOW = 0x00000080;
    public const long WS_EX_NOACTIVATE = 0x08000000;
    public const long WS_EX_TOPMOST = 0x00000008;
    public const long WS_POPUP = 0x80000000;
    public const uint WM_KEYDOWN = 0x0100;
    public const int VK_ESCAPE = 0x1B;
    public const int VK_RIGHT = 0x27;

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;

        public readonly int Width => Right - Left;

        public readonly int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINT
    {
        public int X, Y;
    }

    [LibraryImport("user32.dll", EntryPoint = "FindWindowW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindWindow(string? className, string? windowName);

    [LibraryImport("user32.dll", EntryPoint = "FindWindowExW", StringMarshalling = StringMarshalling.Utf16)]
    public static partial nint FindWindowEx(nint parent, nint childAfter, string? className, string? windowName);

    [LibraryImport("user32.dll")]
    public static partial nint GetWindow(nint hwnd, uint cmd);

    [LibraryImport("user32.dll")]
    public static partial nint GetParent(nint hwnd);

    [LibraryImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    public static partial nint GetWindowLongPtr(nint hwnd, int index);

    [LibraryImport("user32.dll")]
    public static partial uint GetWindowThreadProcessId(nint hwnd, out uint processId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool IsWindowVisible(nint hwnd);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool GetWindowRect(nint hwnd, out RECT rect);

    [LibraryImport("user32.dll")]
    public static partial nint WindowFromPoint(POINT point);

    [LibraryImport("user32.dll", EntryPoint = "PostMessageW")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool PostMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "SendMessageW")]
    public static partial nint SendMessage(nint hwnd, uint msg, nint wParam, nint lParam);

    /// <summary>Alterna "Mostrar ícones da área de trabalho" (comando do menu do DefView).</summary>
    public static void ToggleDesktopIcons(nint defView) => SendMessage(defView, 0x0111 /*WM_COMMAND*/, 0x7402, 0);

    [LibraryImport("user32.dll")]
    public static partial void keybd_event(byte vk, byte scan, uint flags, nuint extraInfo);

    [LibraryImport("user32.dll")]
    public static partial nint GetDC(nint hwnd);

    [LibraryImport("user32.dll")]
    public static partial int ReleaseDC(nint hwnd, nint hdc);

    [LibraryImport("gdi32.dll")]
    public static partial uint GetPixel(nint hdc, int x, int y);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool SetProcessDpiAwarenessContext(nint context);

    public static (byte R, byte G, byte B) ScreenPixel(int x, int y)
    {
        var dc = GetDC(0);
        try
        {
            var v = GetPixel(dc, x, y);
            return ((byte)(v & 0xFF), (byte)((v >> 8) & 0xFF), (byte)((v >> 16) & 0xFF));
        }
        finally
        {
            ReleaseDC(0, dc);
        }
    }

    public static void SendWinD()
    {
        const byte VK_LWIN = 0x5B, VK_D = 0x44;
        const uint KEYUP = 0x2;
        keybd_event(VK_LWIN, 0, 0, 0);
        keybd_event(VK_D, 0, 0, 0);
        keybd_event(VK_D, 0, KEYUP, 0);
        keybd_event(VK_LWIN, 0, KEYUP, 0);
    }

    public static (nint Progman, nint DefView) FindDesktop()
    {
        var progman = FindWindow("Progman", null);
        return (progman, progman == 0 ? 0 : FindWindowEx(progman, 0, "SHELLDLL_DefView", null));
    }

    /// <summary>Primeira janela da classe, entre os filhos de <paramref name="parent"/>, que pertence ao processo.</summary>
    public static nint FindOwnedWindow(nint parent, string className, int processId)
    {
        for (var h = FindWindowEx(parent, 0, className, null); h != 0; h = FindWindowEx(parent, h, className, null))
        {
            GetWindowThreadProcessId(h, out var pid);
            if (pid == processId)
            {
                return h;
            }
        }

        return 0;
    }
}
