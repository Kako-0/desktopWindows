using System.Text.Json;
using System.Text.Json.Serialization;
using DepthClockWin.Core.Logging;

namespace DepthClockWin.Core.Depth;

/// <summary>Conteúdo do <c>meta.json</c> de uma entrada do cache (spec 01; F2-34).</summary>
public sealed record DepthMeta
{
    /// <summary>Versão do pipeline (F2-20): <see cref="DepthDecision.PipelineVersion"/> + identidade dos modelos.</summary>
    public required string PipelineVersion { get; init; }

    public int ImageWidth { get; init; }

    public int ImageHeight { get; init; }

    /// <summary>Modelo vencedor; <c>null</c> se nenhum rodou.</summary>
    public DepthWinner? Winner { get; init; }

    public double SubjectConfidence { get; init; }

    public double DepthConfidence { get; init; }

    public long SubjectMs { get; init; }

    public long DepthMs { get; init; }

    /// <summary>Motivo de desligamento que só depende da imagem (ex.: <c>low-confidence</c>); <c>null</c> = máscara válida.</summary>
    public DepthOffReason? OffReason { get; init; }

    public DateTime CreatedUtc { get; init; }
}

/// <summary>Entrada lida do cache. A máscara é carregada sob demanda com <see cref="MaskCache.LoadMask"/>.</summary>
public sealed record DepthCacheEntry(string Hash, DepthMeta Meta, bool HasMask);

/// <summary>
/// Cache de máscaras por hash do wallpaper (F2-20..F2-23): <c>cache\&lt;hash&gt;\{mask.png, meta.json}</c>.
/// Entrada com outra versão do pipeline conta como ausente. Uso recente = data de modificação da pasta.
/// Arquivos corrompidos são descartados com registro no log (NF-13). Thread-safe.
/// </summary>
public sealed class MaskCache
{
    public const int DefaultCapacity = 50;
    private const string Component = "Cache";
    private const string MetaFile = "meta.json";
    private const string MaskFile = "mask.png";

    private readonly string _root;
    private readonly ILog _log;
    private readonly int _capacity;
    private readonly Func<DateTime> _utcNow;
    private readonly Lock _gate = new();

    public MaskCache(string root, ILog log, int capacity = DefaultCapacity, Func<DateTime>? utcNow = null)
    {
        _root = root;
        _log = log;
        _capacity = capacity;
        _utcNow = utcNow ?? (() => DateTime.UtcNow);
    }

    /// <summary>F2-21: entrada válida para <paramref name="hash"/> nesta versão do pipeline, ou <c>null</c>.</summary>
    public DepthCacheEntry? TryGet(string hash, string pipelineVersion)
    {
        lock (_gate)
        {
            var dir = EntryDirectory(hash);
            var metaPath = Path.Combine(dir, MetaFile);
            if (!File.Exists(metaPath))
            {
                return null;
            }

            DepthMeta? meta;
            try
            {
                using var stream = File.OpenRead(metaPath);
                meta = JsonSerializer.Deserialize(stream, DepthCacheJsonContext.Default.DepthMeta);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                Discard(hash, "meta.json ilegível", ex);
                return null;
            }

            if (meta is null || meta.ImageWidth <= 0 || meta.ImageHeight <= 0)
            {
                Discard(hash, "meta.json inválido");
                return null;
            }

            if (meta.PipelineVersion != pipelineVersion)
            {
                _log.Info(Component, $"{Short(hash)}: versão do pipeline mudou ({meta.PipelineVersion} → {pipelineVersion}); recalculando");
                return null;
            }

            var hasMask = meta.OffReason is null;
            if (hasMask && !File.Exists(Path.Combine(dir, MaskFile)))
            {
                Discard(hash, "mask.png ausente");
                return null;
            }

            Touch(dir);
            return new DepthCacheEntry(hash, meta, hasMask);
        }
    }

    /// <summary>Lê o <c>mask.png</c>; arquivo corrompido é descartado e devolve <c>null</c>.</summary>
    public GrayMap? LoadMask(string hash)
    {
        lock (_gate)
        {
            try
            {
                using var stream = File.OpenRead(Path.Combine(EntryDirectory(hash), MaskFile));
                return GrayPng.Read(new BufferedStream(stream, 1 << 16));
            }
            catch (Exception ex) when (ex is InvalidDataException or EndOfStreamException or IOException or UnauthorizedAccessException)
            {
                Discard(hash, "mask.png ilegível", ex);
                return null;
            }
        }
    }

    /// <summary>Grava a entrada (máscara opcional) de forma atômica e aplica o limite de entradas (F2-23).</summary>
    public void Save(string hash, DepthMeta meta, GrayMap? mask)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(_root);
            var dir = EntryDirectory(hash);
            var tmp = dir + ".tmp";
            if (Directory.Exists(tmp))
            {
                Directory.Delete(tmp, recursive: true);
            }

            Directory.CreateDirectory(tmp);
            if (mask is not null)
            {
                using var stream = new FileStream(Path.Combine(tmp, MaskFile), FileMode.CreateNew, FileAccess.Write);
                GrayPng.Write(stream, mask);
            }

            using (var stream = new FileStream(Path.Combine(tmp, MetaFile), FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, meta, DepthCacheJsonContext.Default.DepthMeta);
            }

            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }

            Directory.Move(tmp, dir);
            Touch(dir);
            Evict();
        }
    }

    /// <summary>
    /// F3-50: "Limpar cache de máscaras". Apaga todas as entradas (inclusive restos <c>.tmp</c>).
    /// Retorna quantas entradas foram apagadas; as que não puderam ser apagadas ficam no log.
    /// </summary>
    public int Clear()
    {
        lock (_gate)
        {
            if (!Directory.Exists(_root))
            {
                return 0;
            }

            var removed = 0;
            foreach (var dir in new DirectoryInfo(_root).EnumerateDirectories().ToList())
            {
                try
                {
                    dir.Delete(recursive: true);
                    if (!dir.Name.EndsWith(".tmp", StringComparison.Ordinal))
                    {
                        removed++;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log.Warn(Component, $"{Short(dir.Name)}: não foi possível apagar", ex);
                }
            }

            _log.Info(Component, $"cache limpo: {removed} entradas apagadas");
            return removed;
        }
    }

    /// <summary>Hashes em cache, do uso mais recente para o mais antigo.</summary>
    public IReadOnlyList<string> Entries()
    {
        lock (_gate)
        {
            return ListByRecency().Select(d => d.Name).ToList();
        }
    }

    private IEnumerable<DirectoryInfo> ListByRecency() =>
        Directory.Exists(_root)
            ? new DirectoryInfo(_root).EnumerateDirectories()
                .Where(d => !d.Name.EndsWith(".tmp", StringComparison.Ordinal))
                .OrderByDescending(d => d.LastWriteTimeUtc)
            : [];

    private void Evict()
    {
        foreach (var old in ListByRecency().Skip(_capacity).ToList())
        {
            try
            {
                old.Delete(recursive: true);
                _log.Info(Component, $"{Short(old.Name)}: removido (limite de {_capacity} entradas)");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn(Component, $"{Short(old.Name)}: não foi possível remover", ex);
            }
        }
    }

    private void Touch(string dir)
    {
        try
        {
            Directory.SetLastWriteTimeUtc(dir, _utcNow());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn(Component, "não foi possível marcar o uso da entrada", ex);
        }
    }

    private void Discard(string hash, string reason, Exception? ex = null)
    {
        _log.Warn(Component, $"{Short(hash)}: entrada corrompida descartada ({reason})", ex);
        try
        {
            Directory.Delete(EntryDirectory(hash), recursive: true);
        }
        catch (Exception deleteEx) when (deleteEx is IOException or UnauthorizedAccessException)
        {
            _log.Warn(Component, $"{Short(hash)}: não foi possível apagar a entrada", deleteEx);
        }
    }

    private string EntryDirectory(string hash)
    {
        if (hash.Length == 0 || hash.Any(c => !char.IsAsciiHexDigit(c)))
        {
            throw new ArgumentException("hash deve ser hexadecimal", nameof(hash));
        }

        return Path.Combine(_root, hash);
    }

    internal static string Short(string hash) => hash.Length > 12 ? hash[..12] : hash;
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DepthMeta))]
internal sealed partial class DepthCacheJsonContext : JsonSerializerContext;
