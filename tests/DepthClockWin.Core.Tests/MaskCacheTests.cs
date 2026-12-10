using DepthClockWin.Core.Depth;
using DepthClockWin.Core.Logging;

namespace DepthClockWin.Core.Tests;

public sealed class MaskCacheTests : IDisposable
{
    private const string Version = "1|a|b";
    private readonly TempDir _dir = new();
    private readonly RecordingLog _log = new();
    private DateTime _now = new(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc);

    private MaskCache NewCache(int capacity = MaskCache.DefaultCapacity) =>
        new(_dir.Path, _log, capacity, () => _now);

    private static string Hash(int i) => i.ToString("x64");

    private static DepthMeta Meta(DepthOffReason? off = null) => new()
    {
        PipelineVersion = Version,
        ImageWidth = 30,
        ImageHeight = 20,
        Winner = DepthWinner.Subject,
        SubjectConfidence = 0.8,
        DepthConfidence = 0.3,
        OffReason = off,
    };

    private static GrayMap Mask()
    {
        var mask = new GrayMap(30, 20);
        for (var i = 0; i < mask.Data.Length; i++)
        {
            mask.Data[i] = (byte)(i * 7);
        }

        return mask;
    }

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void SalvaELe()
    {
        var cache = NewCache();
        cache.Save(Hash(1), Meta(), Mask());

        var entry = cache.TryGet(Hash(1), Version);

        Assert.NotNull(entry);
        Assert.True(entry.HasMask);
        Assert.Equal(Meta(), entry.Meta);
        Assert.Equal(Mask().Data, cache.LoadMask(Hash(1))!.Data);
    }

    [Fact]
    public void ResultadoDesligado_TambemEhCacheado()
    {
        var cache = NewCache();
        cache.Save(Hash(1), Meta(DepthOffReason.LowConfidence), mask: null);

        var entry = cache.TryGet(Hash(1), Version);

        Assert.NotNull(entry);
        Assert.False(entry.HasMask);
        Assert.Equal(DepthOffReason.LowConfidence, entry.Meta.OffReason);
    }

    [Fact]
    public void OutraVersaoDoPipeline_EhMiss()
    {
        var cache = NewCache();
        cache.Save(Hash(1), Meta(), Mask());

        Assert.Null(cache.TryGet(Hash(1), "2|a|b"));
        Assert.Null(cache.TryGet(Hash(2), Version));
    }

    [Fact]
    public void Limite_RemoveOMenosUsado()
    {
        var cache = NewCache(capacity: 3);
        for (var i = 1; i <= 3; i++)
        {
            _now = _now.AddMinutes(1);
            cache.Save(Hash(i), Meta(), Mask());
        }

        _now = _now.AddMinutes(1);
        Assert.NotNull(cache.TryGet(Hash(1), Version)); // 1 passa a ser o mais recente

        _now = _now.AddMinutes(1);
        cache.Save(Hash(4), Meta(), Mask());

        var entries = cache.Entries();
        Assert.Equal([Hash(4), Hash(1), Hash(3)], entries);
        Assert.Null(cache.TryGet(Hash(2), Version));
    }

    [Fact]
    public void MetaCorrompido_DescartaComAviso()
    {
        var cache = NewCache();
        cache.Save(Hash(1), Meta(), Mask());
        File.WriteAllText(Path.Combine(_dir.Path, Hash(1), "meta.json"), "{ nada");

        Assert.Null(cache.TryGet(Hash(1), Version));
        Assert.False(Directory.Exists(Path.Combine(_dir.Path, Hash(1))));
        Assert.Contains(_log.Entries, e => e.Level == LogLevel.Warn && e.Message.Contains("corrompida"));
    }

    [Fact]
    public void MascaraCorrompida_DescartaComAviso()
    {
        var cache = NewCache();
        cache.Save(Hash(1), Meta(), Mask());
        File.WriteAllBytes(Path.Combine(_dir.Path, Hash(1), "mask.png"), [1, 2, 3]);

        Assert.Null(cache.LoadMask(Hash(1)));
        Assert.Null(cache.TryGet(Hash(1), Version));
    }

    [Fact]
    public void HashInvalido_Lanca() =>
        Assert.Throws<ArgumentException>(() => NewCache().TryGet("../fora", Version));
}

public sealed class GrayPngTests
{
    [Fact]
    public void IdaEVolta()
    {
        var map = new GrayMap(37, 11);
        var random = new Random(42);
        random.NextBytes(map.Data);

        using var stream = new MemoryStream();
        GrayPng.Write(stream, map);
        stream.Position = 0;
        var read = GrayPng.Read(stream);

        Assert.Equal((37, 11), (read.Width, read.Height));
        Assert.Equal(map.Data, read.Data);
    }

    [Fact]
    public void ArquivoTruncado_Lanca()
    {
        using var stream = new MemoryStream();
        GrayPng.Write(stream, new GrayMap(10, 10));
        var bytes = stream.ToArray()[..^20];

        Assert.ThrowsAny<Exception>(() => GrayPng.Read(new MemoryStream(bytes)));
    }
}

public sealed class ColorPngTests
{
    [Fact]
    public void WriteBgra_GeraPngRgbaValidoEDesfazPreMultiplicacao()
    {
        // 2 pixels: azul opaco e vermelho com alfa 128 pré-multiplicado (R = 128).
        byte[] bgra = [255, 0, 0, 255, 0, 0, 128, 128];
        using var stream = new MemoryStream();
        GrayPng.WriteBgra(stream, 2, 1, bgra, premultiplied: true);
        var png = stream.ToArray();

        Assert.Equal(0x89, png[0]);
        Assert.Equal(6, png[8 + 8 + 9]); // IHDR: tipo de cor RGBA

        // Descomprime o IDAT e confere os pixels.
        var idatAt = Array.IndexOf(png, (byte)'I', 33);
        Assert.Equal("IDAT", System.Text.Encoding.ASCII.GetString(png, idatAt, 4));
        var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(idatAt - 4));
        using var zlib = new System.IO.Compression.ZLibStream(new MemoryStream(png, idatAt + 4, length), System.IO.Compression.CompressionMode.Decompress);
        var row = new byte[9];
        zlib.ReadExactly(row);
        Assert.Equal(new byte[] { 0, 0, 0, 255, 255, 255, 0, 0, 128 }, row);
    }
}

public sealed class MaskCacheClearTests : IDisposable
{
    private readonly TempDir _dir = new();

    public void Dispose() => _dir.Dispose();

    [Fact]
    public void Clear_ApagaTodasAsEntradas() // F3-50
    {
        var cache = new MaskCache(_dir.Path, new RecordingLog());
        var meta = new DepthMeta { PipelineVersion = "v", ImageWidth = 4, ImageHeight = 4 };
        cache.Save(new string('a', 64), meta, new GrayMap(4, 4));
        cache.Save(new string('b', 64), meta, null);
        Directory.CreateDirectory(Path.Combine(_dir.Path, new string('c', 64) + ".tmp"));

        Assert.Equal(2, cache.Clear());
        Assert.Empty(Directory.EnumerateFileSystemEntries(_dir.Path));
        Assert.Null(cache.TryGet(new string('a', 64), "v"));
    }

    [Fact]
    public void Clear_SemPasta_NaoLanca() =>
        Assert.Equal(0, new MaskCache(Path.Combine(_dir.Path, "nao-existe"), new RecordingLog()).Clear());
}
