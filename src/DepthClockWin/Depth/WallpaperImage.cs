using DepthClockWin.Core.Clock;
using Vortice.WIC;

namespace DepthClockWin.Depth;

/// <summary>
/// Imagem do wallpaper lida com WIC (F2-01/F2-52). Só para threads de background: decodificar um 4K
/// leva centenas de ms. Cada leitura redimensiona a partir do arquivo original.
/// </summary>
internal sealed class WallpaperImage : IDisposable
{
    private readonly IWICImagingFactory _factory;
    private readonly IWICBitmapDecoder _decoder;
    private readonly IWICBitmapFrameDecode _frame;
    private readonly IWICFormatConverter _bgra;

    private WallpaperImage(IWICImagingFactory factory, IWICBitmapDecoder decoder, IWICBitmapFrameDecode frame, IWICFormatConverter bgra)
    {
        _factory = factory;
        _decoder = decoder;
        _frame = frame;
        _bgra = bgra;
        var size = frame.Size;
        Width = size.Width;
        Height = size.Height;
    }

    public int Width { get; }

    public int Height { get; }

    /// <summary>Abre a imagem. Lança se o arquivo não existir ou o formato não for suportado (F2-05).</summary>
    public static WallpaperImage Open(string path)
    {
        var factory = new IWICImagingFactory();
        IWICBitmapDecoder? decoder = null;
        IWICBitmapFrameDecode? frame = null;
        try
        {
            decoder = factory.CreateDecoderFromFileName(path, FileAccess.Read, DecodeOptions.CacheOnDemand);
            frame = decoder.GetFrame(0);
            var converter = factory.CreateFormatConverter();
            converter.Initialize(frame, PixelFormat.Format32bppBGRA).CheckError();
            return new WallpaperImage(factory, decoder, frame, converter);
        }
        catch
        {
            frame?.Dispose();
            decoder?.Dispose();
            factory.Dispose();
            throw;
        }
    }

    /// <summary>Imagem inteira redimensionada para <paramref name="width"/> × <paramref name="height"/>, BGRA, linha a linha.</summary>
    public byte[] ReadBgra(int width, int height, BitmapInterpolationMode mode = BitmapInterpolationMode.Fant)
    {
        using var scaler = _factory.CreateBitmapScaler();
        scaler.Initialize(_bgra, (uint)width, (uint)height, mode);
        var pixels = new byte[width * height * 4];
        scaler.CopyPixels((uint)(width * 4), pixels);
        return pixels;
    }

    /// <summary>
    /// Região <paramref name="region"/> da imagem escalada para <paramref name="scaledWidth"/> ×
    /// <paramref name="scaledHeight"/> (F2-52). Partes fora da imagem ficam transparentes.
    /// </summary>
    public byte[] ReadScaledRegion(int scaledWidth, int scaledHeight, PixelRect region)
    {
        var pixels = new byte[region.Width * region.Height * 4];
        int x0 = Math.Max(region.X, 0), y0 = Math.Max(region.Y, 0);
        int x1 = Math.Min(region.Right, scaledWidth), y1 = Math.Min(region.Bottom, scaledHeight);
        if (x1 <= x0 || y1 <= y0)
        {
            return pixels;
        }

        using var scaler = _factory.CreateBitmapScaler();
        scaler.Initialize(_bgra, (uint)scaledWidth, (uint)scaledHeight, BitmapInterpolationMode.HighQualityCubic);
        var inner = new byte[(x1 - x0) * (y1 - y0) * 4];
        var innerStride = (x1 - x0) * 4;
        scaler.CopyPixels(new Vortice.Mathematics.RectI(x0, y0, x1 - x0, y1 - y0), (uint)innerStride, inner);

        var stride = region.Width * 4;
        for (var y = y0; y < y1; y++)
        {
            Buffer.BlockCopy(inner, (y - y0) * innerStride, pixels, ((y - region.Y) * stride) + ((x0 - region.X) * 4), innerStride);
        }

        return pixels;
    }

    public void Dispose()
    {
        _bgra.Dispose();
        _frame.Dispose();
        _decoder.Dispose();
        _factory.Dispose();
    }
}
