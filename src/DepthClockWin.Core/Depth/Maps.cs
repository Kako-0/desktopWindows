namespace DepthClockWin.Core.Depth;

/// <summary>Mapa de floats (linha a linha, sem padding). Usado no pós-processamento dos modelos.</summary>
public sealed class FloatMap
{
    public FloatMap(int width, int height, float[]? data = null)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "dimensões devem ser positivas");
        }

        data ??= new float[width * height];
        if (data.Length != width * height)
        {
            throw new ArgumentException($"esperado {width * height} valores, veio {data.Length}", nameof(data));
        }

        Width = width;
        Height = height;
        Data = data;
    }

    public int Width { get; }

    public int Height { get; }

    public float[] Data { get; }

    public float this[int x, int y]
    {
        get => Data[(y * Width) + x];
        set => Data[(y * Width) + x] = value;
    }
}

/// <summary>
/// Máscara de 8 bits (0 = fundo, 255 = primeiro plano), guardada no espaço da imagem do wallpaper
/// (F2-11). É o que vai para o cache como <c>mask.png</c>.
/// </summary>
public sealed class GrayMap
{
    public GrayMap(int width, int height, byte[]? data = null)
    {
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "dimensões devem ser positivas");
        }

        data ??= new byte[width * height];
        if (data.Length != width * height)
        {
            throw new ArgumentException($"esperado {width * height} bytes, veio {data.Length}", nameof(data));
        }

        Width = width;
        Height = height;
        Data = data;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Data { get; }

    public byte this[int x, int y] => Data[(y * Width) + x];

    public static GrayMap FromFloat(FloatMap map)
    {
        var bytes = new byte[map.Data.Length];
        for (var i = 0; i < bytes.Length; i++)
        {
            bytes[i] = (byte)Math.Clamp((int)MathF.Round(map.Data[i] * 255f), 0, 255);
        }

        return new GrayMap(map.Width, map.Height, bytes);
    }
}
