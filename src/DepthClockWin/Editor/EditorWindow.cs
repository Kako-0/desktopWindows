using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Logging;
using DepthClockWin.Depth;
using DepthClockWin.Native;
using DepthClockWin.Overlay;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;
using D2DRect = Vortice.Mathematics.Rect;
using NativeRect = DepthClockWin.Native.Rect;

namespace DepthClockWin.Editor;

/// <summary>O que o editor precisa ao abrir: monitor, estilo, posição atual e o estado da profundidade.</summary>
internal sealed record EditorContext(
    MonitorInfo Monitor,
    ClockPreset Preset,
    double Scale,
    int X,
    int Y,
    string? WallpaperHash,
    DepthState Depth,
    TextTone Tone);

/// <summary>Como o editor fechou. <see cref="Saved"/>: posição de tela e escala escolhidas.</summary>
internal sealed record EditorResult(bool Saved, string Reason, int X = 0, int Y = 0, double Scale = 1, double RelativeX = 0, double RelativeY = 0);

/// <summary>
/// Modo Edição (F3-02..F3-09): janela top-level separada, popup layered e topmost cobrindo o monitor
/// alvo. Fora da caixa do relógio, um véu escuro translúcido sobre a tela (os ícones continuam visíveis);
/// dentro da caixa, a prévia fiel: wallpaper do arquivo → hora → camada da frente → data. Recebe foco e
/// teclado normalmente. Cada quadro só atualiza o retângulo que mudou (<c>UpdateLayeredWindowIndirect</c>
/// com <c>prcDirty</c>), então arrastar fica bem acima de 30 fps (F3-07).
/// </summary>
internal sealed class EditorWindow : NativeWindow
{
    public const string ClassName = "DepthClockWin.Editor";
    private const string Component = "Editor";
    private const uint WmAppBackdrop = Win32.WM_APP + 20;
    private const uint WmAppCancel = Win32.WM_APP + 21;
    private const int D2DERR_RECREATE_TARGET = unchecked((int)0x8899000C);

    /// <summary>F3-08: acima disso a oclusão aparece em vermelho.</summary>
    public const double OcclusionWarning = 0.45;

    private static readonly Color4 Veil = new(0f, 0f, 0f, 0.38f);
    /// <summary>Lado da alça de tamanho desenhada nos cantos (DIPs).</summary>
    private const double HandleDips = 10;

    /// <summary>Distância do canto em que a alça ainda pega o clique (DIPs).</summary>
    private const double HandleHitDips = 9;

    private static readonly Color4 ToolbarFill = new(0.13f, 0.13f, 0.14f, 0.97f);
    private static readonly Color4 Accent = new(0f, 0.40f, 0.75f, 1f);
    private static readonly Color4 Warning = new(1f, 0.38f, 0.36f, 1f);

    private readonly EditorContext _context;
    private readonly ILog _log;
    private readonly ClockEditSession _session;
    private CancellationTokenSource _loading = new();
    private DepthState _depth;
    private string? _hash;
    private readonly double _k;

    private ID2D1Factory? _d2d;
    private IDWriteFactory? _dwrite;
    private ID2D1DCRenderTarget? _target;
    private ClockPainter? _painter;
    private ID2D1SolidColorBrush? _brush;
    private IDWriteTextFormat? _labelFormat;
    private IDWriteTextFormat? _buttonFormat;
    private ID2D1Bitmap? _wallpaperBitmap;
    private ID2D1Bitmap? _foregroundBitmap;
    private volatile EditorBackdrop? _backdropReady;
    private EditorBackdrop? _backdrop;

    private nint _memDc;
    private nint _dib;
    private nint _oldBitmap;
    private bool _firstFrame = true;
    private PixelRect _lastBox;
    private PixelRect _lastToolbar;

    private bool _dragging;
    private BoxCorner? _resizing;
    private (int X, int Y) _resizeAnchor;
    private int _resizeOffsetX;
    private int _resizeOffsetY;
    private int _dragOffsetX;
    private int _dragOffsetY;
    private Button _hover;
    private Button _pressed;
    private bool _closing;
    private int _frames;
    private readonly Stopwatch _frameClock = new();
    private double _slowestFrameMs;
    private double _totalFrameMs;

    private enum Button
    {
        None,
        Save,
        Cancel,
        ScaleDown,
        ScaleUp,
        ScaleReset,
    }

    public EditorWindow(EditorContext context, ILog log)
    {
        _context = context;
        _log = log;
        _k = context.Monitor.Dpi / ClockLayout.BaseDpi;
        _depth = context.Depth;
        _hash = context.WallpaperHash;
        _session = new ClockEditSession(
            context.Monitor.Rect, context.Monitor.WorkArea,
            scale => { var l = ClockLayout.Compute(context.Preset, scale, context.Monitor.Dpi); return (l.Width, l.Height); },
            context.X, context.Y, context.Scale);
    }

    /// <summary>Disparado uma vez, quando o editor fecha (salvo ou cancelado). A janela já foi destruída.</summary>
    public event Action<EditorResult>? Closed;

    /// <summary>Hash do wallpaper em que a posição será gravada (o atual quando o editor fechar).</summary>
    public string? WallpaperHash => _hash;

    private PixelRect MonitorRect => _context.Monitor.Rect;

    private bool CanSave => _hash is not null;

    public void Open()
    {
        _d2d = D2D1.D2D1CreateFactory<ID2D1Factory>(Vortice.Direct2D1.FactoryType.SingleThreaded);
        _dwrite = DWrite.DWriteCreateFactory<IDWriteFactory>(Vortice.DirectWrite.FactoryType.Shared);
        _painter = new ClockPainter(_dwrite);
        CreateSurface();

        CreateHandle(ClassName, Win32.WS_EX_LAYERED | Win32.WS_EX_TOPMOST | Win32.WS_EX_TOOLWINDOW, Win32.WS_POPUP, 0, "DepthClockWin — Editar posição");
        Render();
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, MonitorRect.X, MonitorRect.Y, MonitorRect.Width, MonitorRect.Height, Win32.SWP_SHOWWINDOW);
        Win32.SetForegroundWindow(Handle);
        Win32.SetFocus(Handle);
        _log.Info(Component, $"aberto no monitor {MonitorRect.Width}x{MonitorRect.Height} em ({MonitorRect.X},{MonitorRect.Y}); caixa {_session.Box.X},{_session.Box.Y} {_session.Box.Width}x{_session.Box.Height}, escala {_session.Scale:P0}");

        StartBackdropLoad();
    }

    /// <summary>
    /// O estado da profundidade (ou o wallpaper) mudou com o editor aberto — por exemplo, o editor abriu
    /// antes de a máscara sair do cache. Refaz a prévia com o estado novo.
    /// </summary>
    public void UpdateDepth(DepthState depth, string? hash)
    {
        if (_closing || (ReferenceEquals(depth, _depth) && hash == _hash))
        {
            return;
        }

        var reload = depth.Status != _depth.Status || depth.Hash != _depth.Hash || depth.ImagePath != _depth.ImagePath
            || !ReferenceEquals(depth.Mask, _depth.Mask);
        _depth = depth;
        _hash = hash;
        if (reload)
        {
            _log.Info(Component, $"profundidade mudou com o editor aberto ({depth.Status}); refazendo a prévia");
            StartBackdropLoad();
        }

        Render(full: true);
    }

    private void StartBackdropLoad()
    {
        _loading.Cancel();
        _loading.Dispose();
        _loading = new CancellationTokenSource();

        var depth = _depth;
        var (w, h) = (MonitorRect.Width, MonitorRect.Height);
        var cancel = _loading.Token;
        var log = _log;
        _ = Task.Run(() =>
        {
            try
            {
                var watch = Stopwatch.StartNew();
                var backdrop = EditorBackdrop.Load(depth, w, h, cancel);
                if (backdrop is null || cancel.IsCancellationRequested)
                {
                    return;
                }

                _backdropReady = backdrop;
                log.Info(Component, $"prévia pronta em {watch.ElapsedMilliseconds} ms (recorte: {(backdrop.Foreground is null ? "não" : "sim")})");
                PostToSelf(WmAppBackdrop);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                log.Warn(Component, "não foi possível montar a prévia do wallpaper", ex);
            }
        }, cancel);
    }

    /// <summary>F3-09: cancela por evento externo (troca de app, bloqueio, Explorer reiniciou). Pode vir de dentro de um WndProc.</summary>
    public void Cancel(string reason)
    {
        if (!_closing)
        {
            Close(new EditorResult(false, reason));
        }
    }

    // ---------------- Entrada ----------------

    protected override nint WndProc(uint msg, nint wParam, nint lParam)
    {
        switch (msg)
        {
            case Win32.WM_MOUSEACTIVATE:
                return Win32.MA_ACTIVATE;

            case Win32.WM_ACTIVATE when Win32.LowWord(wParam) == Win32.WA_INACTIVE:
                // F3-09: outro app ativo. Fecha fora deste WndProc (a ativação ainda está em andamento).
                PostToSelf(WmAppCancel);
                return 0;

            case WmAppCancel:
                Cancel("outra janela ficou ativa");
                return 0;

            case WmAppBackdrop:
                OnBackdropReady();
                return 0;

            case Win32.WM_SETCURSOR when Win32.LowWord(lParam) == Win32.HTCLIENT:
                Win32.GetCursorPos(out var cursor);
                var at = ToClient(cursor);
                var shape = (_resizing ?? (_dragging ? null : HitHandle(at))) is { } corner
                    ? corner is BoxCorner.TopLeft or BoxCorner.BottomRight ? Win32.IDC_SIZENWSE : Win32.IDC_SIZENESW
                    : _dragging || _session.Box.Contains(at.X + MonitorRect.X, at.Y + MonitorRect.Y)
                        ? Win32.IDC_SIZEALL
                        : HitButton(at) != Button.None ? Win32.IDC_HAND : Win32.IDC_ARROW;
                Win32.SetCursor(Win32.LoadCursor(0, shape));
                return 1;

            case Win32.WM_LBUTTONDOWN:
                OnMouseDown(Win32.LowWord(lParam), Win32.HighWord(lParam));
                return 0;

            case Win32.WM_MOUSEMOVE:
                OnMouseMove(Win32.LowWord(lParam), Win32.HighWord(lParam));
                return 0;

            case Win32.WM_LBUTTONUP:
                OnMouseUp(Win32.LowWord(lParam), Win32.HighWord(lParam));
                return 0;

            case Win32.WM_CAPTURECHANGED:
                _dragging = false;
                _resizing = null;
                return 0;

            case Win32.WM_MOUSEWHEEL:
                var notches = Win32.HighWord(wParam) / Win32.WHEEL_DELTA;
                if (notches != 0 && _session.ScaleBy(notches))
                {
                    Render();
                }

                return 0;

            case Win32.WM_KEYDOWN:
            case Win32.WM_SYSKEYDOWN:
                if (OnKey((int)wParam))
                {
                    return 0;
                }

                break;
        }

        return base.WndProc(msg, wParam, lParam);
    }

    private bool OnKey(int key)
    {
        var step = Win32.IsKeyDown(Win32.VK_SHIFT) ? ClockEditSession.LargeStep : 1;
        var changed = false;
        switch (key)
        {
            case Win32.VK_LEFT: changed = _session.MoveBy(-step, 0); break;
            case Win32.VK_RIGHT: changed = _session.MoveBy(step, 0); break;
            case Win32.VK_UP: changed = _session.MoveBy(0, -step); break;
            case Win32.VK_DOWN: changed = _session.MoveBy(0, step); break;
            case Win32.VK_ADD:
            case Win32.VK_OEM_PLUS: changed = _session.ScaleBy(1); break;
            case Win32.VK_SUBTRACT:
            case Win32.VK_OEM_MINUS: changed = _session.ScaleBy(-1); break;
            case Win32.VK_RETURN: Save(); return true;
            case Win32.VK_ESCAPE: Cancel("Esc"); return true;
            default: return false;
        }

        if (changed)
        {
            Render();
        }

        return true;
    }

    private void OnMouseDown(int x, int y)
    {
        _pressed = HitButton((x, y));
        if (_pressed != Button.None)
        {
            return;
        }

        if (HitHandle((x, y)) is { } handle)
        {
            // Alça: o canto oposto fica fixo; guarda a distância do ponteiro ao canto agarrado.
            var (cx, cy) = CornerPoint(_session.Box, handle);
            _resizing = handle;
            _resizeAnchor = _session.AnchorFor(handle);
            _resizeOffsetX = x + MonitorRect.X - cx;
            _resizeOffsetY = y + MonitorRect.Y - cy;
            Win32.SetCapture(Handle);
            return;
        }

        var box = _session.Box;
        if (box.Contains(x + MonitorRect.X, y + MonitorRect.Y))
        {
            _dragging = true;
            _dragOffsetX = x + MonitorRect.X - box.X;
            _dragOffsetY = y + MonitorRect.Y - box.Y;
            Win32.SetCapture(Handle);
        }
    }

    private void OnMouseMove(int x, int y)
    {
        if (_resizing is { } handle)
        {
            if (_session.ResizeFromCorner(
                handle, _resizeAnchor, x + MonitorRect.X - _resizeOffsetX, y + MonitorRect.Y - _resizeOffsetY))
            {
                Render();
            }

            return;
        }

        if (_dragging)
        {
            if (_session.MoveTo(x + MonitorRect.X - _dragOffsetX, y + MonitorRect.Y - _dragOffsetY))
            {
                Render();
            }

            return;
        }

        var hover = HitButton((x, y));
        if (hover != _hover)
        {
            _hover = hover;
            Render();
        }
    }

    private void OnMouseUp(int x, int y)
    {
        if (_dragging || _resizing is not null)
        {
            var wasResizing = _resizing is not null;
            _dragging = false;
            _resizing = null;
            Win32.ReleaseCapture();
            if (wasResizing)
            {
                Render(); // a alça volta da cor de destaque
            }

            return;
        }

        var pressed = _pressed;
        _pressed = Button.None;
        if (pressed != Button.None && pressed == HitButton((x, y)))
        {
            switch (pressed)
            {
                case Button.Save: Save(); break;
                case Button.Cancel: Cancel("botão Cancelar"); break;
                case Button.ScaleDown: ScaleAndRender(() => _session.ScaleBy(-1)); break;
                case Button.ScaleUp: ScaleAndRender(() => _session.ScaleBy(1)); break;
                case Button.ScaleReset: ScaleAndRender(() => _session.ScaleTo(1.0)); break;
            }
        }
    }

    private void ScaleAndRender(Func<bool> change)
    {
        if (change())
        {
            Render();
        }
    }

    private void Save()
    {
        if (!CanSave)
        {
            return; // sem hash do wallpaper não há onde gravar (o botão aparece desativado)
        }

        var (rx, ry) = _session.RelativePosition;
        Close(new EditorResult(true, "salvo", _session.X, _session.Y, _session.Scale, rx, ry));
    }

    private void Close(EditorResult result)
    {
        _closing = true;
        _loading.Cancel();
        if (_frames > 0)
        {
            var mean = _frames > 1 ? _totalFrameMs / (_frames - 1) : 0;
            _log.Info(Component, $"{result.Reason}; {_frames} quadros, média {mean:F1} ms, o mais lento em {_slowestFrameMs:F1} ms (sem contar o primeiro)");
        }

        Destroy();
        ReleaseGraphics();
        Closed?.Invoke(result);
        Closed = null;
    }

    private (int X, int Y) ToClient(POINT screen) => (screen.X - MonitorRect.X, screen.Y - MonitorRect.Y);

    private Button HitButton((int X, int Y) client)
    {
        var toolbar = ToolbarRect();
        var (save, cancel) = ButtonRects(toolbar);
        if (Contains(save, client) && CanSave)
        {
            return Button.Save;
        }

        if (Contains(cancel, client))
        {
            return Button.Cancel;
        }

        var scale = ScaleRects(toolbar);
        return Contains(scale.Down, client) && _session.CanScaleDown ? Button.ScaleDown
            : Contains(scale.Up, client) && _session.CanScaleUp ? Button.ScaleUp
            : Contains(scale.Value, client) && _session.Scale != 1.0 ? Button.ScaleReset
            : Button.None;

        static bool Contains(PixelRect r, (int X, int Y) p) => p.X >= r.X && p.X < r.Right && p.Y >= r.Y && p.Y < r.Bottom;
    }

    /// <summary>Alça de redimensionamento sob o ponto (cliente), com folga para facilitar o clique.</summary>
    private BoxCorner? HitHandle((int X, int Y) client)
    {
        var reach = (int)(HandleHitDips * _k);
        var box = _session.Box;
        foreach (var corner in Corners)
        {
            var (cx, cy) = CornerPoint(box, corner);
            if (Math.Abs(client.X + MonitorRect.X - cx) <= reach && Math.Abs(client.Y + MonitorRect.Y - cy) <= reach)
            {
                return corner;
            }
        }

        return null;
    }

    private static readonly BoxCorner[] Corners =
        [BoxCorner.TopLeft, BoxCorner.TopRight, BoxCorner.BottomLeft, BoxCorner.BottomRight];

    /// <summary>Ponto do canto da caixa (nas coordenadas da própria caixa).</summary>
    private static (int X, int Y) CornerPoint(PixelRect box, BoxCorner corner) => corner switch
    {
        BoxCorner.TopLeft => (box.X, box.Y),
        BoxCorner.TopRight => (box.Right, box.Y),
        BoxCorner.BottomLeft => (box.X, box.Bottom),
        _ => (box.Right, box.Bottom),
    };

    private void PostToSelf(uint msg)
    {
        var handle = Handle;
        if (handle != 0)
        {
            Win32.PostMessage(handle, msg, 0, 0);
        }
    }

    // ---------------- Desenho ----------------

    private void OnBackdropReady()
    {
        if (_closing || _target is null || Interlocked.Exchange(ref _backdropReady, null) is not { } backdrop)
        {
            return;
        }

        _backdrop = backdrop;
        CreateBackdropBitmaps();
        Render(full: true);
    }

    private unsafe void CreateBackdropBitmaps()
    {
        _wallpaperBitmap?.Dispose();
        _foregroundBitmap?.Dispose();
        _wallpaperBitmap = _foregroundBitmap = null;
        if (_backdrop is not { } b || _target is null)
        {
            return;
        }

        var properties = new BitmapProperties(new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f);
        var size = new SizeI(b.Width, b.Height);
        fixed (byte* pixels = b.Wallpaper)
        {
            _wallpaperBitmap = _target.CreateBitmap(size, (nint)pixels, (uint)(b.Width * 4), properties);
        }

        if (b.Foreground is { } fore)
        {
            fixed (byte* pixels = fore)
            {
                _foregroundBitmap = _target.CreateBitmap(size, (nint)pixels, (uint)(b.Width * 4), properties);
            }
        }
    }

    private void CreateSurface()
    {
        var header = new BITMAPINFOHEADER
        {
            BiSize = Win32.SizeOf<BITMAPINFOHEADER>(),
            BiWidth = MonitorRect.Width,
            BiHeight = -MonitorRect.Height, // top-down
            BiPlanes = 1,
            BiBitCount = 32,
        };
        _memDc = Win32.CreateCompatibleDC(0);
        _dib = Win32.CreateDIBSection(_memDc, header, 0, out _, 0, 0);
        if (_dib == 0)
        {
            Win32.DeleteDC(_memDc);
            _memDc = 0;
            throw new InvalidOperationException($"CreateDIBSection {MonitorRect.Width}x{MonitorRect.Height} falhou");
        }

        _oldBitmap = Win32.SelectObject(_memDc, _dib);
        EnsureTarget();
    }

    private void EnsureTarget()
    {
        if (_target is not null)
        {
            return;
        }

        var properties = new RenderTargetProperties(
            RenderTargetType.Default,
            new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied),
            96f, 96f, RenderTargetUsage.None, FeatureLevel.Default);
        _target = _d2d!.CreateDCRenderTarget(properties);
        _target.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale;
        _brush = _target.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
        _painter!.Bind(_target);
        _labelFormat ??= CreateFormat(FontWeight.Normal, 14);
        _buttonFormat ??= CreateFormat(FontWeight.SemiBold, 14);
        CreateBackdropBitmaps();
    }

    private IDWriteTextFormat CreateFormat(FontWeight weight, double dips)
    {
        var format = _dwrite!.CreateTextFormat("Segoe UI Variable Text", null, weight, FontStyle.Normal, FontStretch.Normal, (float)(dips * _k), "pt-br");
        format.ParagraphAlignment = ParagraphAlignment.Center;
        format.WordWrapping = WordWrapping.NoWrap;
        using var ellipsis = _dwrite.CreateEllipsisTrimmingSign(format);
        format.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, ellipsis);
        return format;
    }

    /// <summary>Barra com oclusão, escala, dicas e botões; embaixo, ou em cima se a caixa estiver embaixo.</summary>
    private PixelRect ToolbarRect()
    {
        var work = _context.Monitor.WorkArea;
        var width = Math.Min((int)(1040 * _k), work.Width - 32);
        var height = (int)(52 * _k);
        var margin = (int)(24 * _k);
        var x = work.X + ((work.Width - width) / 2) - MonitorRect.X;
        var bottom = new PixelRect(x, work.Bottom - margin - height - MonitorRect.Y, width, height);
        var box = _session.Box;
        var boxClient = new PixelRect(box.X - MonitorRect.X, box.Y - MonitorRect.Y, box.Width, box.Height);
        return Intersects(bottom, boxClient)
            ? new PixelRect(x, work.Y + margin - MonitorRect.Y, width, height)
            : bottom;
    }

    private (PixelRect Save, PixelRect Cancel) ButtonRects(PixelRect toolbar)
    {
        var w = (int)(96 * _k);
        var h = (int)(34 * _k);
        var pad = (int)(9 * _k);
        var y = toolbar.Y + ((toolbar.Height - h) / 2);
        var save = new PixelRect(toolbar.Right - pad - w, y, w, h);
        var cancel = new PixelRect(save.X - (int)(8 * _k) - w, y, w, h);
        return (save, cancel);
    }

    /// <summary>Controle de tamanho na barra: "Tamanho [−] 100% [+]", logo depois da oclusão.</summary>
    private (PixelRect Label, PixelRect Down, PixelRect Value, PixelRect Up) ScaleRects(PixelRect toolbar)
    {
        var x = toolbar.X + (int)((16 + 170) * _k);
        var size = (int)(30 * _k);
        var y = toolbar.Y + ((toolbar.Height - size) / 2);
        var label = new PixelRect(x, toolbar.Y, (int)(62 * _k), toolbar.Height);
        var down = new PixelRect(label.Right, y, size, size);
        var value = new PixelRect(down.Right + (int)(4 * _k), y, (int)(52 * _k), size);
        var up = new PixelRect(value.Right + (int)(4 * _k), y, size, size);
        return (label, down, value, up);
    }

    /// <summary>Folga em volta da caixa no retângulo sujo: moldura e alças.</summary>
    private int BoxMargin => (int)Math.Ceiling(HandleDips * _k / 2) + 4;

    private void Render(bool full = false)
    {
        if (_closing || Handle == 0 || _target is null)
        {
            return;
        }

        var watch = Stopwatch.StartNew();
        var box = _session.Box;
        var boxClient = new PixelRect(box.X - MonitorRect.X, box.Y - MonitorRect.Y, box.Width, box.Height);
        var toolbar = ToolbarRect();

        // Só o que mudou: caixa antiga + nova, barra antiga + nova (com folga para a borda).
        var dirty = full || _firstFrame
            ? new PixelRect(0, 0, MonitorRect.Width, MonitorRect.Height)
            : Clip(Union(Union(Inflate(_lastBox, BoxMargin), Inflate(boxClient, BoxMargin)), Union(_lastToolbar, toolbar)));
        _lastBox = boxClient;
        _lastToolbar = toolbar;
        if (dirty.Width <= 0 || dirty.Height <= 0)
        {
            return;
        }

        if (!Draw(dirty, boxClient, toolbar))
        {
            ReleaseTarget();
            EnsureTarget();
            dirty = new PixelRect(0, 0, MonitorRect.Width, MonitorRect.Height);
            Draw(dirty, boxClient, toolbar);
        }

        Present(dirty);
        _firstFrame = false;

        watch.Stop();
        if (_frames++ > 0)
        {
            _slowestFrameMs = Math.Max(_slowestFrameMs, watch.Elapsed.TotalMilliseconds);
            _totalFrameMs += watch.Elapsed.TotalMilliseconds;
        }
    }

    private bool Draw(PixelRect dirty, PixelRect box, PixelRect toolbar)
    {
        var target = _target!;
        target.BindDC(_memDc, new Vortice.RawRect(dirty.X, dirty.Y, dirty.Right, dirty.Bottom));
        target.BeginDraw();
        var origin = Matrix3x2.CreateTranslation(-dirty.X, -dirty.Y);
        target.Transform = origin;
        target.Clear(Veil);

        // Caixa do relógio: a cena real, na ordem das camadas (F2-50).
        var layout = ClockLayout.Compute(_context.Preset, _session.Scale, _context.Monitor.Dpi);
        var boxRect = new D2DRect(box.X, box.Y, box.Width, box.Height);
        if (_wallpaperBitmap is not null)
        {
            target.DrawBitmap(_wallpaperBitmap, boxRect, 1f, Vortice.Direct2D1.BitmapInterpolationMode.NearestNeighbor, boxRect);
        }

        var now = DateTime.Now;
        var culture = CultureInfo.CurrentCulture;
        target.Transform = Matrix3x2.CreateTranslation(box.X - dirty.X, box.Y - dirty.Y);
        _painter!.DrawTime(layout, now, culture, _context.Tone);
        target.Transform = origin;
        if (_foregroundBitmap is not null)
        {
            target.DrawBitmap(_foregroundBitmap, boxRect, 1f, Vortice.Direct2D1.BitmapInterpolationMode.NearestNeighbor, boxRect);
        }

        target.Transform = Matrix3x2.CreateTranslation(box.X - dirty.X, box.Y - dirty.Y);
        _painter.DrawDate(layout, now, culture, _context.Tone);
        target.Transform = origin;

        // Moldura da seleção: linha clara com contorno escuro, visível em qualquer fundo.
        var frameRect = new D2DRect(box.X - 1.5f, box.Y - 1.5f, box.Width + 3, box.Height + 3);
        _brush!.Color = new Color4(0f, 0f, 0f, 0.55f);
        target.DrawRectangle(frameRect, _brush, (float)(3 * _k));
        _brush.Color = new Color4(1f, 1f, 1f, 0.95f);
        target.DrawRectangle(frameRect, _brush, (float)(1.25 * _k));

        // Alças de tamanho nos cantos: quadrado claro com contorno escuro.
        var half = (float)(HandleDips * _k / 2);
        foreach (var corner in Corners)
        {
            var (cx, cy) = CornerPoint(box, corner);
            var handleRect = new D2DRect(cx - half, cy - half, half * 2, half * 2);
            _brush.Color = _resizing == corner ? Accent : new Color4(1f, 1f, 1f, 1f);
            target.FillRectangle(handleRect, _brush);
            _brush.Color = new Color4(0f, 0f, 0f, 0.7f);
            target.DrawRectangle(handleRect, _brush, (float)(1 * _k));
        }

        DrawToolbar(target, toolbar, layout, box);

        var result = target.EndDraw();
        if (result.Code == D2DERR_RECREATE_TARGET)
        {
            return false;
        }

        result.CheckError();
        Win32.GdiFlush();
        return true;
    }

    private void DrawToolbar(ID2D1DCRenderTarget target, PixelRect toolbar, ClockLayout layout, PixelRect box)
    {
        var brush = _brush!;
        var radius = (float)(8 * _k);
        brush.Color = ToolbarFill;
        target.FillRoundedRectangle(new RoundedRectangle
        {
            Rect = new Vortice.RawRectF(toolbar.X, toolbar.Y, toolbar.Right, toolbar.Bottom),
            RadiusX = radius,
            RadiusY = radius,
        }, brush);

        var pad = (float)(16 * _k);
        var x = toolbar.X + pad;

        // F3-08: oclusão da caixa da hora, em vermelho acima de 45%.
        var timeBox = new PixelRect(box.X + layout.TimeBox.X, box.Y + layout.TimeBox.Y, layout.TimeBox.Width, layout.TimeBox.Height);
        var occlusion = _backdrop?.Occlusion(timeBox);
        var (occlusionText, occlusionColor) = occlusion is { } o
            ? ($"Oclusão {o * 100:0}%", o > OcclusionWarning ? Warning : new Color4(1f, 1f, 1f, 1f))
            : (DepthLabel(), new Color4(0.8f, 0.8f, 0.8f, 1f));
        var width = (float)(170 * _k);
        brush.Color = occlusionColor;
        target.DrawText(occlusionText, _buttonFormat!, new D2DRect(x, toolbar.Y, width, toolbar.Height), brush);
        x += width;

        // Controle de tamanho (F3-04/F3-05): − e + em passos de 5%; clicar no valor volta a 100%.
        var scale = ScaleRects(toolbar);
        brush.Color = new Color4(1f, 1f, 1f, 0.9f);
        target.DrawText("Tamanho", _labelFormat!, ToD2D(scale.Label), brush);
        DrawButton(target, scale.Down, "−", primary: false, enabled: _session.CanScaleDown, _hover == Button.ScaleDown);
        if (_hover == Button.ScaleReset)
        {
            brush.Color = new Color4(0.30f, 0.30f, 0.32f, 1f);
            var r = (float)(4 * _k);
            target.FillRoundedRectangle(new RoundedRectangle
            {
                Rect = new Vortice.RawRectF(scale.Value.X, scale.Value.Y, scale.Value.Right, scale.Value.Bottom),
                RadiusX = r,
                RadiusY = r,
            }, brush);
        }

        brush.Color = new Color4(1f, 1f, 1f, 1f);
        _buttonFormat!.TextAlignment = TextAlignment.Center;
        target.DrawText($"{_session.Scale * 100:0}%", _buttonFormat, ToD2D(scale.Value), brush);
        _buttonFormat.TextAlignment = TextAlignment.Leading;
        DrawButton(target, scale.Up, "+", primary: false, enabled: _session.CanScaleUp, _hover == Button.ScaleUp);
        x = scale.Up.Right + pad;

        var (save, cancel) = ButtonRects(toolbar);
        var hint = CanSave
            ? "Arraste · setas (Shift: 10 px) · roda ou +/− · Enter/Esc"
            : "Wallpaper não identificado: a posição não pode ser salva";
        brush.Color = new Color4(1f, 1f, 1f, 0.62f);
        target.DrawText(hint, _labelFormat!, new D2DRect(x, toolbar.Y, Math.Max(cancel.X - x - pad, 0), toolbar.Height), brush);

        DrawButton(target, cancel, "Cancelar", primary: false, enabled: true, _hover == Button.Cancel);
        DrawButton(target, save, "Salvar", primary: true, enabled: CanSave, _hover == Button.Save);
    }

    private void DrawButton(ID2D1DCRenderTarget target, PixelRect rect, string text, bool primary, bool enabled, bool hover)
    {
        var brush = _brush!;
        var radius = (float)(4 * _k);
        brush.Color = !enabled
            ? new Color4(0.25f, 0.25f, 0.26f, 1f)
            : primary
                ? hover ? new Color4(0.10f, 0.47f, 0.82f, 1f) : Accent
                : hover ? new Color4(0.30f, 0.30f, 0.32f, 1f) : new Color4(0.22f, 0.22f, 0.24f, 1f);
        target.FillRoundedRectangle(new RoundedRectangle
        {
            Rect = new Vortice.RawRectF(rect.X, rect.Y, rect.Right, rect.Bottom),
            RadiusX = radius,
            RadiusY = radius,
        }, brush);

        brush.Color = enabled ? new Color4(1f, 1f, 1f, 1f) : new Color4(1f, 1f, 1f, 0.4f);
        _buttonFormat!.TextAlignment = TextAlignment.Center;
        target.DrawText(text, _buttonFormat, new D2DRect(rect.X, rect.Y, rect.Width, rect.Height), brush);
        _buttonFormat.TextAlignment = TextAlignment.Leading;
    }

    private static D2DRect ToD2D(PixelRect r) => new(r.X, r.Y, r.Width, r.Height);

    private string DepthLabel() => _depth.Status switch
    {
        DepthStatus.Active => "Oclusão …",
        DepthStatus.Processing => "Calculando…",
        DepthStatus.Off => "Sem profundidade",
        _ => "Carregando…",
    };

    private unsafe void Present(PixelRect dirty)
    {
        var position = new POINT { X = MonitorRect.X, Y = MonitorRect.Y };
        var size = new SIZE { Cx = MonitorRect.Width, Cy = MonitorRect.Height };
        var source = default(POINT);
        var blend = new BLENDFUNCTION { BlendOp = Win32.AC_SRC_OVER, SourceConstantAlpha = 255, AlphaFormat = Win32.AC_SRC_ALPHA };
        var dirtyRect = new NativeRect { Left = dirty.X, Top = dirty.Y, Right = dirty.Right, Bottom = dirty.Bottom };
        var screenDc = Win32.GetDC(0);
        try
        {
            var info = new UPDATELAYEREDWINDOWINFO
            {
                CbSize = Win32.SizeOf<UPDATELAYEREDWINDOWINFO>(),
                HdcDst = screenDc,
                PptDst = &position,
                Psize = &size,
                HdcSrc = _memDc,
                PptSrc = &source,
                Pblend = &blend,
                DwFlags = Win32.ULW_ALPHA,
                PrcDirty = &dirtyRect,
            };
            if (!Win32.UpdateLayeredWindowIndirect(Handle, &info))
            {
                _log.Warn(Component, $"UpdateLayeredWindowIndirect falhou: erro {Marshal.GetLastPInvokeError()}");
            }
        }
        finally
        {
            Win32.ReleaseDC(0, screenDc);
        }
    }

    // ---------------- Recursos ----------------

    private void ReleaseTarget()
    {
        _wallpaperBitmap?.Dispose();
        _foregroundBitmap?.Dispose();
        _wallpaperBitmap = _foregroundBitmap = null;
        _painter?.ReleaseTargetResources();
        _brush?.Dispose();
        _brush = null;
        _target?.Dispose();
        _target = null;
    }

    private void ReleaseGraphics()
    {
        ReleaseTarget();
        _painter?.Dispose();
        _labelFormat?.Dispose();
        _buttonFormat?.Dispose();
        _dwrite?.Dispose();
        _d2d?.Dispose();
        _painter = null;
        _labelFormat = _buttonFormat = null;
        _dwrite = null;
        _d2d = null;
        _backdrop = null;

        if (_memDc != 0)
        {
            Win32.SelectObject(_memDc, _oldBitmap);
            Win32.DeleteDC(_memDc);
            _memDc = 0;
        }

        if (_dib != 0)
        {
            Win32.DeleteObject(_dib);
            _dib = 0;
        }

        _loading.Dispose();
    }

    protected override void OnDestroyed()
    {
        // Destruída por fora (sessão encerrando, etc.): conta como cancelamento.
        if (!_closing)
        {
            _closing = true;
            _loading.Cancel();
            ReleaseGraphics();
            Closed?.Invoke(new EditorResult(false, "janela destruída"));
            Closed = null;
        }
    }

    private static bool Intersects(PixelRect a, PixelRect b) =>
        a.X < b.Right && b.X < a.Right && a.Y < b.Bottom && b.Y < a.Bottom;

    private static PixelRect Union(PixelRect a, PixelRect b)
    {
        if (a.Width <= 0 || a.Height <= 0)
        {
            return b;
        }

        if (b.Width <= 0 || b.Height <= 0)
        {
            return a;
        }

        int x = Math.Min(a.X, b.X), y = Math.Min(a.Y, b.Y);
        return new PixelRect(x, y, Math.Max(a.Right, b.Right) - x, Math.Max(a.Bottom, b.Bottom) - y);
    }

    private static PixelRect Inflate(PixelRect r, int by) =>
        r.Width <= 0 || r.Height <= 0 ? r : new PixelRect(r.X - by, r.Y - by, r.Width + (2 * by), r.Height + (2 * by));

    private PixelRect Clip(PixelRect r)
    {
        int x0 = Math.Max(r.X, 0), y0 = Math.Max(r.Y, 0);
        int x1 = Math.Min(r.Right, MonitorRect.Width), y1 = Math.Min(r.Bottom, MonitorRect.Height);
        return new PixelRect(x0, y0, Math.Max(x1 - x0, 0), Math.Max(y1 - y0, 0));
    }
}
