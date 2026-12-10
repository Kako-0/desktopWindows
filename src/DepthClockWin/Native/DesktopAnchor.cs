using DepthClockWin.Core.Clock;

namespace DepthClockWin.Native;

/// <summary>
/// Ancoragem no desktop do Windows 11 24H2+ (F1-02, validada pelo spike no build 26300):
/// a janela do relógio vira filha do <c>SHELLDLL_DefView</c> que é filho do <c>Progman</c>, no
/// topo do z-order, <b>acima</b> do <c>SysListView32</c>.
/// <para>
/// Abaixo da lista de ícones o relógio some quando os ícones estão visíveis (a lista cobre o DefView
/// inteiro); como filho do <c>WorkerW</c> criado pelo <c>0x052C</c> ele não aparece. Por isso o relógio
/// fica por cima dos ícones e continua click-through; arrumar os ícones fica a cargo do usuário.
/// </para>
/// Não envia <c>0x052C</c> (F1-03).
/// </summary>
internal sealed class DesktopAnchor
{
    public const string ProgmanClass = "Progman";
    public const string DefViewClass = "SHELLDLL_DefView";
    public const string ListViewClass = "SysListView32";

    private nint _progman;

    /// <summary>DefView ao qual a janela está ancorada; 0 se não ancorada.</summary>
    public nint DefView { get; private set; }

    /// <summary>Procura o <c>DefView</c> filho do <c>Progman</c>. Retorna 0 se não existir.</summary>
    public static (nint Progman, nint DefView) FindDesktop()
    {
        var progman = Win32.FindWindow(ProgmanClass, null);
        var defView = progman == 0 ? 0 : Win32.FindWindowEx(progman, 0, DefViewClass, null);
        return (progman, defView);
    }

    /// <summary>Faz da <paramref name="window"/> filha do DefView, em <paramref name="screenRect"/>.</summary>
    public bool TryAnchor(nint window, PixelRect screenRect)
    {
        var (progman, defView) = FindDesktop();
        if (defView == 0)
        {
            Reset();
            return false;
        }

        var style = (nuint)Win32.GetWindowLongPtr(window, Win32.GWL_STYLE);
        style = (style & ~(nuint)Win32.WS_POPUP) | Win32.WS_CHILD;
        Win32.SetWindowLongPtr(window, Win32.GWL_STYLE, (nint)style);

        if (Win32.SetParent(window, defView) == 0 && Win32.GetParent(window) != defView)
        {
            Reset();
            return false;
        }

        _progman = progman;
        DefView = defView;
        return Move(window, screenRect, show: true);
    }

    /// <summary>Reposiciona e redimensiona, mantendo a janela no topo do z-order do DefView.</summary>
    public bool Move(nint window, PixelRect screenRect, bool show = false)
    {
        if (DefView == 0)
        {
            return false;
        }

        var p = new POINT { X = screenRect.X, Y = screenRect.Y };
        Win32.ScreenToClient(DefView, ref p);
        var flags = Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER | (show ? Win32.SWP_SHOWWINDOW : 0);
        return Win32.SetWindowPos(window, Win32.HWND_TOP, p.X, p.Y, screenRect.Width, screenRect.Height, flags);
    }

    /// <summary>
    /// F1-05: a ancoragem continua válida se a janela existe, é filha do DefView guardado e esse
    /// DefView ainda é o filho atual do Progman.
    /// </summary>
    public bool IsStillValid(nint window)
    {
        if (DefView == 0 || window == 0 || !Win32.IsWindow(window) || !Win32.IsWindow(DefView))
        {
            return false;
        }

        var (progman, defView) = FindDesktop();
        return progman == _progman && defView == DefView && Win32.GetParent(window) == DefView;
    }

    /// <summary>Critério de aceite 1: a janela é o primeiro filho do DefView (acima do <c>SysListView32</c>).</summary>
    public bool IsOnTop(nint window) => DefView != 0 && Win32.GetWindow(DefView, Win32.GW_CHILD) == window;

    /// <summary>Recoloca a janela no topo do z-order do DefView, sem mover.</summary>
    public bool BringToTop(nint window) =>
        DefView != 0 && Win32.SetWindowPos(window, Win32.HWND_TOP, 0, 0, 0, 0,
            Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER);

    public void Reset()
    {
        _progman = 0;
        DefView = 0;
    }
}
