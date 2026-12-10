using System.Globalization;
using System.Numerics;
using DepthClockWin.Core.Clock;
using DepthClockWin.Depth;
using DepthClockWin.Native;
using Vortice.DCommon;
using Vortice.Direct2D1;
using Vortice.DirectWrite;
using Vortice.DXGI;
using Vortice.Mathematics;

namespace DepthClockWin.Overlay;

/// <summary>
/// Desenha o relógio com Direct2D/DirectWrite num DIB BGRA pré-multiplicado do tamanho da caixa do
/// relógio (F1-10/F1-11), pronto para <c>UpdateLayeredWindow</c>. Trabalha em pixels físicos
/// (render target a 96 DPI); a conversão de DIPs vem do <see cref="ClockLayout"/>.
/// Só é usado na thread do overlay.
/// </summary>
/// <summary>Camadas da caixa do relógio (F2-50). O diagnóstico desenha cada uma em separado.</summary>
[Flags]
internal enum ClockLayers
{
    Time = 1,
    Cutout = 2,
    Date = 4,
    All = Time | Cutout | Date,
}

internal sealed class ClockRenderer : IDisposable
{
    private const int D2DERR_RECREATE_TARGET = unchecked((int)0x8899000C);

    // Cor do probe (só em --probe, para os testes de integração amostrarem um pixel conhecido).
    public static readonly Color4 ProbeColor = new(1f, 0f, 1f, 1f);
    public const int ProbeBandHeight = 24;

    private readonly ID2D1Factory _d2d;
    private readonly IDWriteFactory _dwrite;
    private ID2D1DCRenderTarget? _target;
    private ID2D1SolidColorBrush? _textBrush;
    private ID2D1SolidColorBrush? _shadowBrush;
    private ID2D1SolidColorBrush? _probeBrush;
    private ID2D1Bitmap? _cutoutBitmap;
    private Cutout? _cutoutFor;

    private ClockLayout? _formatsFor;
    private string? _formatsLocale;
    private IDWriteTextFormat? _timeFormat;
    private IDWriteTextFormat? _dateFormat;

    private nint _memDc;
    private nint _bitmap;
    private nint _bits;
    private nint _oldBitmap;
    private int _width;
    private int _height;

    public ClockRenderer()
    {
        _d2d = D2D1.D2D1CreateFactory<ID2D1Factory>(Vortice.Direct2D1.FactoryType.SingleThreaded);
        _dwrite = DWrite.DWriteCreateFactory<IDWriteFactory>(Vortice.DirectWrite.FactoryType.Shared);
    }

    /// <summary>DC com o último quadro desenhado (válido até o próximo <see cref="Render"/>).</summary>
    public nint SurfaceDc => _memDc;

    /// <summary>
    /// Desenha, nesta ordem (F2-50): hora → recorte do primeiro plano → data. O recorte, quando há,
    /// cobre a caixa do relógio inteira. Retorna <c>false</c> se o Direct2D pediu para recriar o alvo.
    /// </summary>
    public bool Render(ClockLayout layout, DateTime now, CultureInfo culture, bool probe, Cutout? cutout = null, ClockLayers layers = ClockLayers.All)
    {
        EnsureSurface(layout.Width, layout.Height);
        EnsureTarget();
        EnsureFormats(layout, culture);

        var target = _target!;
        target.BindDC(_memDc, new Vortice.RawRect(0, 0, layout.Width, layout.Height));
        target.BeginDraw();
        target.Clear(new Color4(0f, 0f, 0f, 0f));

        if (layers.HasFlag(ClockLayers.Time))
        {
            DrawLine(ClockText.FormatTime(now), _timeFormat!, layout.TimeBox, layout.PixelsPerDip, shadowAlpha: 0.10f);
        }

        if (layers.HasFlag(ClockLayers.Cutout) && cutout is not null && cutout.Width == layout.Width && cutout.Height == layout.Height)
        {
            target.DrawBitmap(EnsureCutoutBitmap(cutout), 1f, Vortice.Direct2D1.BitmapInterpolationMode.NearestNeighbor);
        }

        // Faixa do probe depois do recorte: os testes de integração amostram essa cor.
        if (probe)
        {
            target.FillRectangle(new Vortice.Mathematics.Rect(0, 0, layout.Width, ProbeBandHeight), _probeBrush!);
        }

        if (layers.HasFlag(ClockLayers.Date))
        {
            DrawLine(ClockText.FormatLongDate(now, culture), _dateFormat!, layout.DateBox, layout.PixelsPerDip, shadowAlpha: 0.16f);
        }

        var result = target.EndDraw();
        if (result.Code == D2DERR_RECREATE_TARGET)
        {
            ReleaseTarget();
            return false;
        }

        result.CheckError();
        Win32.GdiFlush();
        return true;
    }

    // F1-14: texto branco com sombra suave. A sombra é o mesmo texto em preto translúcido, desenhado
    // em volta (8 direções) e levemente abaixo — barato e sem efeitos do Direct2D.
    private void DrawLine(string text, IDWriteTextFormat format, PixelRect box, double pxPerDip, float shadowAlpha)
    {
        using var layout = _dwrite.CreateTextLayout(text, format, box.Width, box.Height);
        var origin = new Vector2(box.X, box.Y);
        var radius = (float)(1.5 * pxPerDip);
        var drop = new Vector2(0, (float)(1.0 * pxPerDip));

        _shadowBrush!.Opacity = shadowAlpha;
        for (var i = 0; i < 8; i++)
        {
            var angle = i * MathF.PI / 4;
            var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * radius;
            _target!.DrawTextLayout(origin + offset + drop, layout, _shadowBrush, DrawTextOptions.None);
        }

        _target!.DrawTextLayout(origin + drop, layout, _shadowBrush, DrawTextOptions.None);
        _target.DrawTextLayout(origin, layout, _textBrush!, DrawTextOptions.None);
    }

    /// <summary>Cópia do último quadro (BGRA pré-multiplicado, linha a linha). Só para diagnóstico.</summary>
    public byte[] CopySurface()
    {
        var pixels = new byte[_width * _height * 4];
        System.Runtime.InteropServices.Marshal.Copy(_bits, pixels, 0, pixels.Length);
        return pixels;
    }

    // O bitmap do recorte só é recriado quando o recorte muda (F2-51); a cada minuto é reaproveitado.
    private unsafe ID2D1Bitmap EnsureCutoutBitmap(Cutout cutout)
    {
        if (_cutoutBitmap is not null && ReferenceEquals(_cutoutFor, cutout))
        {
            return _cutoutBitmap;
        }

        _cutoutBitmap?.Dispose();
        var properties = new BitmapProperties(new PixelFormat(Format.B8G8R8A8_UNorm, Vortice.DCommon.AlphaMode.Premultiplied), 96f, 96f);
        fixed (byte* pixels = cutout.Pixels)
        {
            _cutoutBitmap = _target!.CreateBitmap(new Vortice.Mathematics.SizeI(cutout.Width, cutout.Height), (nint)pixels, (uint)(cutout.Width * 4), properties);
        }

        _cutoutFor = cutout;
        return _cutoutBitmap;
    }

    private void EnsureSurface(int width, int height)
    {
        if (_memDc != 0 && width == _width && height == _height)
        {
            return;
        }

        ReleaseSurface();
        _memDc = Win32.CreateCompatibleDC(0);
        var header = new BITMAPINFOHEADER
        {
            BiSize = Win32.SizeOf<BITMAPINFOHEADER>(),
            BiWidth = width,
            BiHeight = -height, // top-down
            BiPlanes = 1,
            BiBitCount = 32,
        };
        _bitmap = Win32.CreateDIBSection(_memDc, header, 0, out _bits, 0, 0);
        if (_bitmap == 0)
        {
            ReleaseSurface();
            throw new InvalidOperationException($"CreateDIBSection {width}x{height} falhou");
        }

        _oldBitmap = Win32.SelectObject(_memDc, _bitmap);
        _width = width;
        _height = height;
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
        _target = _d2d.CreateDCRenderTarget(properties);
        _target.TextAntialiasMode = Vortice.Direct2D1.TextAntialiasMode.Grayscale; // ClearType não funciona com alfa
        _textBrush = _target.CreateSolidColorBrush(new Color4(1f, 1f, 1f, 1f));
        _shadowBrush = _target.CreateSolidColorBrush(new Color4(0f, 0f, 0f, 1f));
        _probeBrush = _target.CreateSolidColorBrush(ProbeColor);
    }

    private void EnsureFormats(ClockLayout layout, CultureInfo culture)
    {
        var locale = string.IsNullOrEmpty(culture.Name) ? "en-us" : culture.Name;
        if (_formatsFor == layout && _formatsLocale == locale)
        {
            return;
        }

        _timeFormat?.Dispose();
        _dateFormat?.Dispose();
        var preset = layout.Preset;
        _timeFormat = CreateFormat(preset.TimeFontFamily, preset.TimeFontWeight, layout.TimeFontSizePx, locale);
        _dateFormat = CreateFormat(preset.DateFontFamily, preset.DateFontWeight, layout.DateFontSizePx, locale);
        _formatsFor = layout;
        _formatsLocale = locale;
    }

    private IDWriteTextFormat CreateFormat(string family, int weight, float sizePx, string locale)
    {
        var format = _dwrite.CreateTextFormat(family, null, (FontWeight)weight, FontStyle.Normal, FontStretch.Normal, sizePx, locale);
        format.TextAlignment = TextAlignment.Center;
        format.ParagraphAlignment = ParagraphAlignment.Center;
        format.WordWrapping = WordWrapping.NoWrap;
        using var ellipsis = _dwrite.CreateEllipsisTrimmingSign(format);
        format.SetTrimming(new Trimming { Granularity = TrimmingGranularity.Character }, ellipsis);
        return format;
    }

    private void ReleaseTarget()
    {
        _cutoutBitmap?.Dispose();
        _cutoutBitmap = null;
        _cutoutFor = null;
        _textBrush?.Dispose();
        _shadowBrush?.Dispose();
        _probeBrush?.Dispose();
        _target?.Dispose();
        _textBrush = _shadowBrush = _probeBrush = null;
        _target = null;
    }

    private void ReleaseSurface()
    {
        if (_memDc != 0)
        {
            if (_oldBitmap != 0)
            {
                Win32.SelectObject(_memDc, _oldBitmap);
            }

            Win32.DeleteDC(_memDc);
        }

        if (_bitmap != 0)
        {
            Win32.DeleteObject(_bitmap);
        }

        _memDc = _bitmap = _oldBitmap = _bits = 0;
        _width = _height = 0;
    }

    public void Dispose()
    {
        _timeFormat?.Dispose();
        _dateFormat?.Dispose();
        ReleaseTarget();
        ReleaseSurface();
        _dwrite.Dispose();
        _d2d.Dispose();
    }
}
