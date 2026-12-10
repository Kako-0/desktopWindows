using System.IO.Compression;
using System.Runtime.InteropServices;

namespace DepthClockWin.IntegrationTests;

/// <summary>
/// Captura de diagnóstico de um retângulo da tela em PNG. Só com DEPTHCLOCK_SHOTS=1 (desligada por
/// padrão, como no spike). O app em si nunca captura a tela (NF-21).
/// </summary>
internal static partial class Screenshot
{
    public static bool Enabled => Environment.GetEnvironmentVariable("DEPTHCLOCK_SHOTS") == "1";

    public static void SaveIfEnabled(string name, TestNative.RECT r)
    {
        if (!Enabled)
        {
            return;
        }

        var path = Path.Combine(AppContext.BaseDirectory, name);
        File.WriteAllBytes(path, EncodePng(Capture(r), r.Width, r.Height));
        TestContext.Current.SendDiagnosticMessage($"captura salva: {path}");
    }

    private static unsafe byte[] Capture(TestNative.RECT r)
    {
        var screen = TestNative.GetDC(0);
        var mem = CreateCompatibleDC(screen);
        var header = stackalloc int[10];
        header[0] = 40; header[1] = r.Width; header[2] = -r.Height; header[3] = 1 | (32 << 16);
        var bitmap = CreateDIBSection(mem, (nint)header, 0, out var bits, 0, 0);
        var old = SelectObject(mem, bitmap);
        try
        {
            BitBlt(mem, 0, 0, r.Width, r.Height, screen, r.Left, r.Top, 0x00CC0020 /*SRCCOPY*/);
            var bgra = new byte[r.Width * r.Height * 4];
            Marshal.Copy(bits, bgra, 0, bgra.Length);
            return bgra;
        }
        finally
        {
            SelectObject(mem, old);
            DeleteObject(bitmap);
            DeleteDC(mem);
            TestNative.ReleaseDC(0, screen);
        }
    }

    private static byte[] EncodePng(byte[] bgra, int width, int height)
    {
        var raw = new MemoryStream();
        for (var y = 0; y < height; y++)
        {
            raw.WriteByte(0); // filtro None
            for (var x = 0; x < width; x++)
            {
                var i = ((y * width) + x) * 4;
                raw.WriteByte(bgra[i + 2]);
                raw.WriteByte(bgra[i + 1]);
                raw.WriteByte(bgra[i]);
            }
        }

        var idat = new MemoryStream();
        using (var z = new ZLibStream(idat, CompressionLevel.Optimal, leaveOpen: true))
        {
            raw.Position = 0;
            raw.CopyTo(z);
        }

        var png = new MemoryStream();
        png.Write([137, 80, 78, 71, 13, 10, 26, 10]);
        var ihdr = new byte[13];
        WriteBigEndian(ihdr, 0, (uint)width);
        WriteBigEndian(ihdr, 4, (uint)height);
        ihdr[8] = 8; // bits por canal
        ihdr[9] = 2; // RGB
        Chunk(png, "IHDR", ihdr);
        Chunk(png, "IDAT", idat.ToArray());
        Chunk(png, "IEND", []);
        return png.ToArray();
    }

    private static void Chunk(Stream png, string type, byte[] data)
    {
        var length = new byte[4];
        WriteBigEndian(length, 0, (uint)data.Length);
        png.Write(length);
        var typed = new byte[4 + data.Length];
        System.Text.Encoding.ASCII.GetBytes(type, typed);
        data.CopyTo(typed, 4);
        png.Write(typed);
        var crc = new byte[4];
        WriteBigEndian(crc, 0, Crc32(typed));
        png.Write(crc);
    }

    private static uint Crc32(byte[] data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in data)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return ~crc;
    }

    private static void WriteBigEndian(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateCompatibleDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteDC(nint hdc);

    [LibraryImport("gdi32.dll")]
    private static partial nint SelectObject(nint hdc, nint obj);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DeleteObject(nint obj);

    [LibraryImport("gdi32.dll")]
    private static partial nint CreateDIBSection(nint hdc, nint bmi, uint usage, out nint bits, nint section, uint offset);

    [LibraryImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool BitBlt(nint dst, int x, int y, int w, int h, nint src, int sx, int sy, uint rop);
}
