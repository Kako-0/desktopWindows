using System.Runtime.InteropServices;
using DepthClockWin.Native;

namespace DepthClockWin.Overlay;

/// <summary>
/// Janela do relógio (F1-01): layered, click-through, sem foco e fora do Alt+Tab. Nasce como popup
/// oculto e vira <c>WS_CHILD</c> do DefView em <see cref="DesktopAnchor.TryAnchor"/>. Só exibe bitmaps
/// prontos com <c>UpdateLayeredWindow</c> (F1-10); não desenha nada sozinha.
/// </summary>
internal sealed class ClockOverlayWindow : NativeWindow
{
    public const string ClassName = "DepthClockWin.Overlay";

    public const uint ExStyle =
        Win32.WS_EX_LAYERED | Win32.WS_EX_TRANSPARENT | Win32.WS_EX_NOACTIVATE | Win32.WS_EX_TOOLWINDOW;

    /// <summary>O DPI efetivo da janela mudou (o pai mudou de monitor ou de escala).</summary>
    public event Action? DpiChanged;

    /// <summary>A janela foi destruída — por nós ou porque o Explorer destruiu o DefView.</summary>
    public event Action? Destroyed;

    public void Create() => CreateHandle(ClassName, ExStyle, Win32.WS_POPUP, 0, "DepthClockWin");

    /// <summary>Aplica o bitmap BGRA pré-multiplicado selecionado em <paramref name="sourceDc"/>.</summary>
    public bool Present(nint sourceDc, int width, int height, out int error)
    {
        var screenDc = Win32.GetDC(0);
        try
        {
            var size = new SIZE { Cx = width, Cy = height };
            var origin = default(POINT);
            var blend = new BLENDFUNCTION
            {
                BlendOp = Win32.AC_SRC_OVER,
                SourceConstantAlpha = 255,
                AlphaFormat = Win32.AC_SRC_ALPHA,
            };
            var ok = Win32.UpdateLayeredWindow(Handle, screenDc, 0, size, sourceDc, origin, 0, blend, Win32.ULW_ALPHA);
            error = ok ? 0 : Marshal.GetLastPInvokeError();
            return ok;
        }
        finally
        {
            Win32.ReleaseDC(0, screenDc);
        }
    }

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case Win32.WM_NCHITTEST:
                return Win32.HTTRANSPARENT;
            case Win32.WM_DPICHANGED_AFTERPARENT:
                DpiChanged?.Invoke();
                return 0;
            default:
                return base.WndProc(msg, wParam, lParam);
        }
    }

    protected override void OnDestroyed() => Destroyed?.Invoke();
}
