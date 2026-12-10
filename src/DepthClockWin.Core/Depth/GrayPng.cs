using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace DepthClockWin.Core.Depth;

/// <summary>
/// PNG em tons de cinza de 8 bits (sem entrelaçamento), suficiente para o <c>mask.png</c> do cache.
/// Fica no Core para ser testável fora do Windows (sem WIC).
/// </summary>
public static class GrayPng
{
    private static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static void Write(Stream output, GrayMap map)
    {
        output.Write(Signature);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, map.Width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], map.Height);
        header[8] = 8;  // bits por amostra
        header[9] = 0;  // tons de cinza
        header[10] = 0; // deflate
        header[11] = 0; // filtros padrão
        header[12] = 0; // sem entrelaçamento
        WriteChunk(output, "IHDR", header);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            // Filtro "Sub" por linha: máscaras têm longas sequências iguais, que viram zeros.
            var row = new byte[map.Width + 1];
            row[0] = 1;
            for (var y = 0; y < map.Height; y++)
            {
                var offset = y * map.Width;
                row[1] = map.Data[offset];
                for (var x = 1; x < map.Width; x++)
                {
                    row[x + 1] = (byte)(map.Data[offset + x] - map.Data[offset + x - 1]);
                }

                zlib.Write(row);
            }
        }

        WriteChunk(output, "IDAT", compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(output, "IEND", []);
    }

    /// <summary>
    /// PNG RGBA de 8 bits a partir de BGRA linha a linha (diagnóstico). Com
    /// <paramref name="premultiplied"/>, desfaz a pré-multiplicação (o PNG guarda alfa direto).
    /// </summary>
    public static void WriteBgra(Stream output, int width, int height, ReadOnlySpan<byte> bgra, bool premultiplied)
    {
        if (width <= 0 || height <= 0 || bgra.Length != width * height * 4)
        {
            throw new ArgumentException("dimensões não batem com o buffer", nameof(bgra));
        }

        output.Write(Signature);

        Span<byte> header = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header, width);
        BinaryPrimitives.WriteInt32BigEndian(header[4..], height);
        header[8] = 8;  // bits por amostra
        header[9] = 6;  // RGBA
        WriteChunk(output, "IHDR", header);

        using var compressed = new MemoryStream();
        using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
        {
            var row = new byte[(width * 4) + 1]; // filtro 0
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var i = ((y * width) + x) * 4;
                    int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2], a = bgra[i + 3];
                    if (premultiplied && a is > 0 and < 255)
                    {
                        r = Math.Min(255, ((r * 255) + (a / 2)) / a);
                        g = Math.Min(255, ((g * 255) + (a / 2)) / a);
                        b = Math.Min(255, ((b * 255) + (a / 2)) / a);
                    }

                    var o = 1 + (x * 4);
                    row[o] = (byte)r;
                    row[o + 1] = (byte)g;
                    row[o + 2] = (byte)b;
                    row[o + 3] = (byte)a;
                }

                zlib.Write(row);
            }
        }

        WriteChunk(output, "IDAT", compressed.GetBuffer().AsSpan(0, (int)compressed.Length));
        WriteChunk(output, "IEND", []);
    }

    /// <exception cref="InvalidDataException">Arquivo não é um PNG cinza de 8 bits válido.</exception>
    public static GrayMap Read(Stream input)
    {
        Span<byte> sig = stackalloc byte[8];
        input.ReadExactly(sig);
        if (!sig.SequenceEqual(Signature))
        {
            throw new InvalidDataException("assinatura PNG inválida");
        }

        int width = 0, height = 0;
        using var idat = new MemoryStream();
        Span<byte> lengthAndType = stackalloc byte[8];
        Span<byte> crc = stackalloc byte[4];
        while (true)
        {
            input.ReadExactly(lengthAndType);
            var length = BinaryPrimitives.ReadInt32BigEndian(lengthAndType);
            var type = Encoding.ASCII.GetString(lengthAndType[4..]);
            if (length < 0)
            {
                throw new InvalidDataException("tamanho de chunk inválido");
            }

            var data = new byte[length];
            input.ReadExactly(data);
            input.ReadExactly(crc);
            if (BinaryPrimitives.ReadUInt32BigEndian(crc) != Crc(lengthAndType[4..], data))
            {
                throw new InvalidDataException($"CRC inválido no chunk {type}");
            }

            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(data);
                height = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(4));
                if (data[8] != 8 || data[9] != 0 || data[12] != 0 || width <= 0 || height <= 0)
                {
                    throw new InvalidDataException("só PNG cinza de 8 bits sem entrelaçamento é suportado");
                }
            }
            else if (type == "IDAT")
            {
                idat.Write(data);
            }
            else if (type == "IEND")
            {
                break;
            }
        }

        if (width == 0)
        {
            throw new InvalidDataException("IHDR ausente");
        }

        idat.Position = 0;
        using var zlib = new ZLibStream(idat, CompressionMode.Decompress);
        var pixels = new byte[width * height];
        var previous = new byte[width];
        var current = new byte[width];
        for (var y = 0; y < height; y++)
        {
            var filter = zlib.ReadByte();
            if (filter < 0)
            {
                throw new InvalidDataException("dados de imagem truncados");
            }

            zlib.ReadExactly(current);
            Unfilter(filter, current, previous);
            current.CopyTo(pixels, y * width);
            (previous, current) = (current, previous);
        }

        return new GrayMap(width, height, pixels);
    }

    private static void Unfilter(int filter, byte[] row, byte[] prior)
    {
        for (var x = 0; x < row.Length; x++)
        {
            int a = x > 0 ? row[x - 1] : 0, b = prior[x], c = x > 0 ? prior[x - 1] : 0;
            row[x] = filter switch
            {
                0 => row[x],
                1 => (byte)(row[x] + a),
                2 => (byte)(row[x] + b),
                3 => (byte)(row[x] + ((a + b) >> 1)),
                4 => (byte)(row[x] + Paeth(a, b, c)),
                _ => throw new InvalidDataException($"filtro PNG {filter} inválido"),
            };
        }
    }

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c, pa = Math.Abs(p - a), pb = Math.Abs(p - b), pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> buffer = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(buffer, data.Length);
        output.Write(buffer);
        var typeBytes = Encoding.ASCII.GetBytes(type);
        output.Write(typeBytes);
        output.Write(data);
        BinaryPrimitives.WriteUInt32BigEndian(buffer, Crc(typeBytes, data));
        output.Write(buffer);
    }

    private static uint Crc(ReadOnlySpan<byte> type, ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in type) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        foreach (var b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
