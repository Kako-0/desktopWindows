using System.Diagnostics;
using System.Runtime.InteropServices;
using DepthClockWin.Core.Diagnostics;

namespace DepthClockWin.Native;

/// <summary>
/// Base de janelas Win32 cruas. Registra a classe uma vez e despacha as mensagens para a instância
/// (via <c>GWLP_USERDATA</c>). Exceções nunca atravessam o WndProc (NF-11): vão para
/// <see cref="UnhandledException"/> e a mensagem segue para <c>DefWindowProc</c>.
/// <para>
/// NF-07: cada mensagem é cronometrada; acima de <see cref="ResourceLimits.OverlayBlock"/> vai para
/// <see cref="SlowMessage"/>. O tempo passado em loops modais (<see cref="EnterModalLoop"/>, como o
/// menu da bandeja) não conta: neles a thread continua despachando mensagens.
/// </para>
/// </summary>
internal abstract class NativeWindow
{
    private const int GWLP_USERDATA = -21;
    private static readonly HashSet<string> RegisteredClasses = [];

    private static readonly long BlockThreshold = (long)(ResourceLimits.OverlayBlock.TotalSeconds * Stopwatch.Frequency);

    // Ticks passados dentro de loops modais nesta thread (as janelas são todas da thread do overlay).
    [ThreadStatic]
    private static long t_modalTicks;

    private GCHandle _self;

    /// <summary>Recebe exceções lançadas dentro do WndProc de qualquer janela.</summary>
    public static Action<NativeWindow, uint, Exception>? UnhandledException { get; set; }

    /// <summary>NF-07: uma mensagem prendeu a thread por mais de 50 ms (janela, mensagem, tempo).</summary>
    public static Action<NativeWindow, uint, TimeSpan>? SlowMessage { get; set; }

    /// <summary>
    /// Marca um loop modal (ex.: <c>TrackPopupMenuEx</c>): o tempo dentro dele não conta como bloqueio
    /// da mensagem que o abriu.
    /// </summary>
    public static ModalLoop EnterModalLoop() => new(Stopwatch.GetTimestamp());

    public readonly struct ModalLoop(long startedAt) : IDisposable
    {
        public void Dispose() => t_modalTicks += Stopwatch.GetTimestamp() - startedAt;
    }

    /// <summary>Handle atual; <c>0</c> se a janela não existe (ainda não criada ou já destruída).</summary>
    public nint Handle { get; private set; }

    public bool IsAlive => Handle != 0 && Win32.IsWindow(Handle);

    protected void CreateHandle(string className, uint exStyle, uint style, nint parent, string title = "")
    {
        if (Handle != 0)
        {
            throw new InvalidOperationException("janela já criada");
        }

        var instance = Win32.GetModuleHandle(null);
        RegisterClass(className, instance);

        _self = GCHandle.Alloc(this);
        var hwnd = Win32.CreateWindowEx(exStyle, className, title, style, 0, 0, 1, 1, parent, 0, instance, GCHandle.ToIntPtr(_self));
        if (hwnd == 0)
        {
            var error = Marshal.GetLastPInvokeError();
            _self.Free();
            throw new InvalidOperationException($"CreateWindowEx({className}) falhou: erro {error}");
        }
    }

    /// <summary>Destrói a janela, se ainda existir.</summary>
    public void Destroy()
    {
        if (Handle != 0 && Win32.IsWindow(Handle))
        {
            Win32.DestroyWindow(Handle);
        }
    }

    protected virtual nint WndProc(uint msg, nint wParam, nint lParam) =>
        Win32.DefWindowProc(Handle, msg, wParam, lParam);

    /// <summary>A janela foi destruída (por nós ou porque o pai foi destruído). <see cref="Handle"/> já é 0.</summary>
    protected virtual void OnDestroyed()
    {
    }

    private static unsafe void RegisterClass(string className, nint instance)
    {
        if (!RegisteredClasses.Add(className))
        {
            return;
        }

        fixed (char* name = className)
        {
            var wc = new WNDCLASSEXW
            {
                CbSize = Win32.SizeOf<WNDCLASSEXW>(),
                LpfnWndProc = &StaticWndProc,
                HInstance = instance,
                LpszClassName = name,
            };
            if (Win32.RegisterClassEx(wc) == 0)
            {
                RegisteredClasses.Remove(className);
                throw new InvalidOperationException($"RegisterClassEx({className}) falhou: erro {Marshal.GetLastPInvokeError()}");
            }
        }
    }

    [UnmanagedCallersOnly]
    private static unsafe nint StaticWndProc(nint hwnd, uint msg, nint wParam, nint lParam)
    {
        if (msg == Win32.WM_NCCREATE)
        {
            // CREATESTRUCTW.lpCreateParams é o primeiro campo.
            var param = *(nint*)lParam;
            Win32.SetWindowLongPtr(hwnd, GWLP_USERDATA, param);
            if (GCHandle.FromIntPtr(param).Target is NativeWindow created)
            {
                created.Handle = hwnd;
            }
        }

        var userData = Win32.GetWindowLongPtr(hwnd, GWLP_USERDATA);
        if (userData == 0 || GCHandle.FromIntPtr(userData).Target is not NativeWindow window)
        {
            return Win32.DefWindowProc(hwnd, msg, wParam, lParam);
        }

        var startedAt = Stopwatch.GetTimestamp();
        var modalBefore = t_modalTicks;
        nint result;
        try
        {
            result = window.WndProc(msg, wParam, lParam);
        }
        catch (Exception ex)
        {
            UnhandledException?.Invoke(window, msg, ex);
            result = Win32.DefWindowProc(hwnd, msg, wParam, lParam);
        }

        var busy = Stopwatch.GetTimestamp() - startedAt - (t_modalTicks - modalBefore);
        if (busy > BlockThreshold)
        {
            ReportSlow(window, msg, Stopwatch.GetElapsedTime(0, busy));
        }

        if (msg == Win32.WM_NCDESTROY)
        {
            Win32.SetWindowLongPtr(hwnd, GWLP_USERDATA, 0);
            window.Handle = 0;
            window._self.Free();
            try
            {
                window.OnDestroyed();
            }
            catch (Exception ex)
            {
                UnhandledException?.Invoke(window, msg, ex);
            }
        }

        return result;
    }

    private static void ReportSlow(NativeWindow window, uint msg, TimeSpan busy)
    {
        try
        {
            SlowMessage?.Invoke(window, msg, busy);
        }
        catch (Exception ex)
        {
            UnhandledException?.Invoke(window, msg, ex);
        }
    }
}

/// <summary>
/// Janela top-level oculta que recebe broadcasts (<c>TaskbarCreated</c>, <c>WM_TIMECHANGE</c>,
/// <c>WM_DISPLAYCHANGE</c>, <c>WM_POWERBROADCAST</c>…), timers e o callback da bandeja.
/// Janelas message-only e janelas filhas não recebem broadcasts, por isso ela existe.
/// </summary>
internal sealed class MessageWindow : NativeWindow
{
    public const string ClassName = "DepthClockWin.Host";

    private readonly Func<uint, nint, nint, nint?> _handler;

    public MessageWindow(Func<uint, nint, nint, nint?> handler) => _handler = handler;

    public void Create() => CreateHandle(ClassName, Win32.WS_EX_TOOLWINDOW, Win32.WS_POPUP, 0, "DepthClockWin");

    protected override nint WndProc(uint msg, nint wParam, nint lParam) =>
        _handler(msg, wParam, lParam) ?? base.WndProc(msg, wParam, lParam);
}
