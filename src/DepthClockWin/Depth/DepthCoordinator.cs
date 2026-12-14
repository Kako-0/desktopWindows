using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime;
using DepthClockWin.Core.Clock;
using DepthClockWin.Core.Depth;
using DepthClockWin.Core.Diagnostics;
using DepthClockWin.Core.Logging;
using DepthClockWin.Core.Settings;
using DepthClockWin.Native;

namespace DepthClockWin.Depth;

/// <summary>
/// Fase 2 em tempo de execução: resolve o wallpaper do monitor alvo, consulta o cache, roda o pipeline
/// quando falta máscara, aplica as regras de desligamento e monta o recorte da caixa do relógio.
/// <para>
/// Tudo roda fora da thread do overlay (spec 01, NF-07): uma thread de trabalho (resolução, cache,
/// decisão, recorte) e uma thread por inferência, ambas com prioridade abaixo do normal (NF-08).
/// Pedidos repetidos se juntam (vale o último). Exceções viram "efeito desligado" (NF-10).
/// </para>
/// </summary>
internal sealed class DepthCoordinator : IDisposable
{
    private const string Component = "Depth";

    private readonly DepthPipeline _pipeline;
    private readonly MaskCache _cache;
    private readonly SettingsStore _settings;
    private readonly ILog _log;
    private readonly Func<WallpaperSnapshot> _resolve;
    private readonly Thread _worker;
    private readonly AutoResetEvent _wake = new(false);
    private readonly ConcurrentQueue<InferenceResult> _results = new();
    private readonly WallpaperWatcher? _watcher;

    private volatile bool _stopping;
    private int _refreshRequested;
    private int _forceRequested;
    private int _clearRequested;
    private string _refreshReason = "";
    private CutoutKey? _cutoutRequested;
    private volatile CutoutKey? _cutoutAccepted;
    private volatile DepthState _state = DepthState.Initial;

    // Só na thread de trabalho:
    private WallpaperSnapshot? _lastSnapshot;
    private string? _currentHash;
    private Inflight? _inflight;

    public DepthCoordinator(DepthPipeline pipeline, MaskCache cache, SettingsStore settings, ILog log, Func<WallpaperSnapshot>? resolve = null)
    {
        _pipeline = pipeline;
        _cache = cache;
        _settings = settings;
        _log = log;
        _resolve = resolve ?? (() => WallpaperSource.Resolve(settings.Current.MonitorDevicePath)); // F3-42
        _watcher = resolve is null ? new WallpaperWatcher(log, OnWallpaperFolderChanged) : null;
        _worker = new Thread(WorkLoop) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "DepthClockWin.Depth" };
    }

    public DepthState State => _state;

    /// <summary><c>--dump-layers</c>: o recorte também leva o wallpaper e a máscara da região.</summary>
    public bool KeepDiagnostics { get; init; }

    /// <summary>Novo estado do efeito. Disparado na thread de trabalho.</summary>
    public event Action<DepthState>? StateChanged;

    /// <summary>Recorte pronto. Disparado na thread de trabalho.</summary>
    public event Action<Cutout>? CutoutReady;

    /// <summary>F2-41: o efeito foi desligado e o aviso deste wallpaper ainda não tinha sido mostrado.</summary>
    public event Action<DepthOffReason>? NoticeRequested;

    public void Start()
    {
        _worker.Start();
        _watcher?.Start();
    }

    /// <summary>
    /// Pede uma nova verificação do wallpaper (F2-02). Sem <paramref name="force"/>, nada acontece se o
    /// arquivo, o modo de ajuste e o monitor continuarem iguais.
    /// </summary>
    public void RequestRefresh(string reason, bool force = false)
    {
        Volatile.Write(ref _refreshReason, reason);
        if (force)
        {
            Interlocked.Exchange(ref _forceRequested, 1);
        }

        Interlocked.Exchange(ref _refreshRequested, 1);
        _wake.Set();
    }

    /// <summary>
    /// F3-50: apaga o cache de máscaras (na thread de trabalho, sem disputar com uma gravação) e recalcula
    /// o wallpaper atual. <paramref name="done"/> recebe quantas entradas foram apagadas.
    /// </summary>
    public void RequestClearCache(Action<int>? done = null)
    {
        Volatile.Write(ref _clearDone, done);
        Interlocked.Exchange(ref _clearRequested, 1);
        _wake.Set();
    }

    private Action<int>? _clearDone;

    /// <summary>Pede o recorte para <paramref name="key"/> (F2-51). Pedidos repetidos da mesma chave são ignorados.</summary>
    public void RequestCutout(CutoutKey key)
    {
        if (key == _cutoutAccepted)
        {
            return;
        }

        _cutoutAccepted = key;
        Interlocked.Exchange(ref _cutoutRequested, key);
        _wake.Set();
    }

    // Chamado numa thread do pool; pode chegar durante o Dispose.
    private void OnWallpaperFolderChanged(string reason)
    {
        if (_stopping)
        {
            return;
        }

        try
        {
            RequestRefresh(reason);
        }
        catch (ObjectDisposedException)
        {
        }
    }

    // ---------------- Thread de trabalho ----------------

    private void WorkLoop()
    {
        while (!_stopping)
        {
            _wake.WaitOne();
            if (_stopping)
            {
                break;
            }

            while (_results.TryDequeue(out var result))
            {
                Guard("resultado da inferência", () => HandleInferenceResult(result), turnOff: true);
            }

            if (Interlocked.Exchange(ref _clearRequested, 0) == 1)
            {
                if (!Guard("limpeza do cache", ClearCache))
                {
                    Interlocked.Exchange(ref _clearDone, null)?.Invoke(0);
                }
            }

            if (Interlocked.Exchange(ref _refreshRequested, 0) == 1)
            {
                var force = Interlocked.Exchange(ref _forceRequested, 0) == 1;
                var reason = Volatile.Read(ref _refreshReason);
                Guard("verificação do wallpaper", () => Refresh(force, reason), turnOff: true);
            }

            if (Interlocked.Exchange(ref _cutoutRequested, null) is { } key)
            {
                Guard("recorte", () => BuildCutout(key), turnOff: true);
            }
        }

        CancelInflight();
    }

    /// <summary>
    /// NF-10: nenhuma exceção sai da thread de trabalho. Com <paramref name="turnOff"/>, um erro inesperado
    /// desliga o efeito do wallpaper atual (o relógio continua, sem recorte) em vez de deixar o estado
    /// preso em "processando" ou com um recorte que nunca chega.
    /// </summary>
    private bool Guard(string what, Action action, bool turnOff = false)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            _log.Error(Component, $"erro em {what}", ex);
            if (turnOff)
            {
                try
                {
                    CancelInflight();
                    PublishOff(_currentHash, _lastSnapshot?.Path, DepthOffReason.InferenceFailed, $"erro em {what}");
                }
                catch (Exception inner)
                {
                    _log.Error(Component, "erro ao desligar o efeito", inner);
                }
            }

            return false;
        }
    }

    private void ClearCache()
    {
        CancelInflight();
        var removed = _cache.Clear();
        _log.Info(Component, $"cache de máscaras limpo a pedido do usuário ({removed} entradas)");
        Interlocked.Exchange(ref _clearDone, null)?.Invoke(removed);
        RequestRefresh("cache limpo", force: true);
    }

    private void Refresh(bool force, string reason)
    {
        WallpaperSnapshot snap;
        try
        {
            snap = _resolve();
        }
        catch (Exception ex)
        {
            _log.Error(Component, "IDesktopWallpaper falhou", ex);
            _lastSnapshot = null;
            SetTarget(null);
            PublishOff(null, null, DepthOffReason.WallpaperUnreadable);
            return;
        }

        if (!force && snap == _lastSnapshot)
        {
            return;
        }

        _lastSnapshot = snap;
        _log.Info(Component,
            $"wallpaper ({reason}): \"{snap.Path}\", ajuste {snap.Position}, monitor {snap.MonitorWidth}x{snap.MonitorHeight}");
        if (snap.MissingOriginal is { } original)
        {
            _log.Info(Component, $"o arquivo original \"{original}\" não existe mais; usando a cópia que o Windows guarda (F2-06)");
        }

        if (!snap.FileExists)
        {
            SetTarget(null);
            PublishOff(null, snap.Path, DepthOffReason.WallpaperUnreadable, "arquivo ausente ou sem imagem");
            return;
        }

        string hash;
        try
        {
            hash = WallpaperSource.Hash(snap.Path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn(Component, "não foi possível ler o wallpaper para o hash", ex);
            SetTarget(null);
            PublishOff(null, snap.Path, DepthOffReason.WallpaperUnreadable);
            return;
        }

        SetTarget(hash);
        if (snap.Position != DesktopWallpaperPosition.Fill)
        {
            PublishOff(hash, snap.Path, DepthOffReason.FitModeUnsupported); // F2-04
            return;
        }

        if (_inflight?.Hash == hash)
        {
            return; // já está calculando este wallpaper
        }

        var entry = _cache.TryGet(hash, _pipeline.Version);
        if (entry is not null)
        {
            var mask = entry.HasMask ? _cache.LoadMask(hash) : null;
            if (!entry.HasMask || mask is not null)
            {
                _log.Info(Component, $"{Short(hash)}: cache hit");
                Finish(hash, snap, entry.Meta, mask, fromCache: true);
                return;
            }
        }

        _log.Info(Component, $"{Short(hash)}: cache miss");
        if (!CanRead(snap.Path, out var readError))
        {
            _log.Warn(Component, $"{Short(hash)}: imagem ilegível", readError);
            PublishOff(hash, snap.Path, DepthOffReason.WallpaperUnreadable); // F2-05
            return;
        }

        StartInference(hash, snap.Path);
    }

    // Wallpaper alvo mudou: a inferência de outro wallpaper não serve mais.
    private void SetTarget(string? hash)
    {
        _currentHash = hash;
        if (_inflight is { } inflight && inflight.Hash != hash)
        {
            _log.Info(Component, $"{Short(inflight.Hash)}: inferência cancelada (wallpaper mudou)");
            CancelInflight();
        }
    }

    private void Finish(string hash, WallpaperSnapshot snap, DepthMeta meta, GrayMap? mask, bool fromCache = false)
    {
        if (meta.OffReason is { } intrinsic || mask is null)
        {
            PublishOff(hash, snap.Path, meta.OffReason ?? DepthOffReason.InferenceFailed,
                $"Cs={meta.SubjectConfidence:F3}, Cd={meta.DepthConfidence:F3}");
            return;
        }

        var fill = new FillMapping(meta.ImageWidth, meta.ImageHeight, snap.MonitorWidth, snap.MonitorHeight);
        var coverage = MaskOps.CoverageOnMonitor(mask, fill);
        var off = DepthDecision.EvaluatePlacement(coverage, minTimeOcclusion: null, _pipeline.Thresholds);
        if (off is { } reason)
        {
            PublishOff(hash, snap.Path, reason, $"cobertura {coverage:P1}");
            return;
        }

        _log.Info(Component,
            $"{Short(hash)}: profundidade ativa; vencedor {meta.Winner}, Cs={meta.SubjectConfidence:F3}, " +
            $"Cd={meta.DepthConfidence:F3}, cobertura {coverage:P1}, máscara {mask.Width}x{mask.Height}");
        Publish(new DepthState { Status = DepthStatus.Active, Hash = hash, ImagePath = snap.Path, Fill = fill, Mask = mask, FromCache = fromCache });
    }

    // ---------------- Inferência ----------------

    private sealed record Inflight(string Hash, CancellationTokenSource Cancellation);

    private sealed record InferenceResult(string Hash, PipelineOutput? Output, Exception? Error, bool Canceled);

    private void StartInference(string hash, string path)
    {
        var cts = new CancellationTokenSource();
        _inflight = new Inflight(hash, cts);
        Publish(new DepthState { Status = DepthStatus.Processing, Hash = hash, ImagePath = path });
        _log.Info(Component, $"{Short(hash)}: inferência iniciada (versão do pipeline {_pipeline.Version})");

        var thread = new Thread(() =>
        {
            InferenceResult result;
            try
            {
                result = new InferenceResult(hash, _pipeline.Run(path, cts.Token), null, false);
            }
            catch (Exception) when (cts.IsCancellationRequested)
            {
                result = new InferenceResult(hash, null, null, true);
            }
            catch (Exception ex)
            {
                result = new InferenceResult(hash, null, ex, false);
            }

            _results.Enqueue(result);
            _wake.Set();
        })
        {
            IsBackground = true,
            Priority = ThreadPriority.BelowNormal,
            Name = "DepthClockWin.Inference",
        };
        thread.Start();
    }

    private void HandleInferenceResult(InferenceResult result)
    {
        if (_inflight?.Hash == result.Hash)
        {
            _inflight.Cancellation.Dispose();
            _inflight = null;
        }

        try
        {
            if (result.Canceled || result.Hash != _currentHash || _lastSnapshot is not { } snap)
            {
                return;
            }

            if (result.Output is not { } output)
            {
                // F2-36. Não vai para o cache: um modelo ausente pode aparecer depois.
                _log.Error(Component, $"{Short(result.Hash)}: inferência falhou", result.Error);
                PublishOff(result.Hash, snap.Path, DepthOffReason.InferenceFailed);
                return;
            }

            var a = output.Analysis;
            if (output.TotalMs > ResourceLimits.Inference.TotalMilliseconds)
            {
                _log.Warn(Component, $"{Short(result.Hash)}: inferência levou {output.TotalMs} ms (meta NF-02: < {ResourceLimits.Inference.TotalSeconds:F0} s)");
            }

            _log.Info(Component,
                $"{Short(result.Hash)}: inferência em {output.TotalMs} ms (profundidade {output.DepthMs} ms, sujeito {output.SubjectMs} ms; " +
                $"{output.WorkerThreads} threads do ONNX Runtime abaixo do normal); " +
                $"Cs={a.Subject.Value:F3} (decisão {a.Subject.Decision:F3} × compacidade {a.Subject.Compactness:F3}), " +
                $"Cd={a.Depth.Value:F3} (separação {a.Depth.Separation:F3} × nitidez {a.Depth.Sharpness:F3}); " +
                $"vencedor {a.Winner}{(a.OffReason is { } r ? $"; {r.Code()}" : "")}");

            var meta = output.ToMeta(_pipeline.Version);
            try
            {
                _cache.Save(result.Hash, meta, a.Mask);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn(Component, $"{Short(result.Hash)}: não foi possível gravar no cache", ex);
            }

            Finish(result.Hash, snap, meta, a.Mask);
        }
        finally
        {
            // F2-35/NF-03: os buffers da inferência (centenas de MB no LOH) voltam ao sistema.
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            LogMemoryAfterInference(result.Hash);
        }
    }

    /// <summary>NF-03/NF-04: memória depois da inferência (sessões descartadas) e pico do processo.</summary>
    private void LogMemoryAfterInference(string hash)
    {
        using var process = Process.GetCurrentProcess();
        var workingSet = process.WorkingSet64;
        var peak = process.PeakWorkingSet64;
        var text = $"{Short(hash)}: memória depois da inferência: working set {ResourceLimits.Megabytes(workingSet)}, " +
            $"pico do processo {ResourceLimits.Megabytes(peak)}";
        if (workingSet > ResourceLimits.IdleWorkingSetBytes || peak > ResourceLimits.PeakWorkingSetBytes)
        {
            _log.Warn(Component, $"{text} (metas: < {ResourceLimits.Megabytes(ResourceLimits.IdleWorkingSetBytes)} em repouso, " +
                $"< {ResourceLimits.Megabytes(ResourceLimits.PeakWorkingSetBytes)} de pico)");
        }
        else
        {
            _log.Info(Component, text);
        }
    }

    private void CancelInflight()
    {
        if (_inflight is { } inflight)
        {
            inflight.Cancellation.Cancel();
            _inflight = null; // o resultado cancelado é descartado quando chegar
        }
    }

    private static bool CanRead(string path, out Exception? error)
    {
        try
        {
            using var image = WallpaperImage.Open(path);
            error = null;
            return image.Width > 0 && image.Height > 0;
        }
        catch (Exception ex)
        {
            error = ex;
            return false;
        }
    }

    // ---------------- Recorte ----------------

    private void BuildCutout(CutoutKey key)
    {
        var state = _state;
        if (state is not { Status: DepthStatus.Active, Fill: { } fill, Mask: { } mask, ImagePath: { } path } ||
            state.Hash != key.Hash || fill.MonitorWidth != key.MonitorWidth || fill.MonitorHeight != key.MonitorHeight)
        {
            return;
        }

        var watch = Stopwatch.StartNew();
        byte[] pixels;
        using (var image = WallpaperImage.Open(path))
        {
            if (image.Width != fill.ImageWidth || image.Height != fill.ImageHeight)
            {
                _log.Warn(Component, "o arquivo do wallpaper mudou de tamanho; verificando de novo");
                RequestRefresh("arquivo do wallpaper mudou", force: true);
                return;
            }

            // F2-52: pixels da mesma imagem que o Windows exibe, escalada por s e deslocada pelo offset.
            var (scaledWidth, scaledHeight) = fill.ScaledImageSize;
            var ox = (int)Math.Round(fill.OffsetX, MidpointRounding.AwayFromZero);
            var oy = (int)Math.Round(fill.OffsetY, MidpointRounding.AwayFromZero);
            var region = new PixelRect(key.Box.X - ox, key.Box.Y - oy, key.Box.Width, key.Box.Height);
            pixels = image.ReadScaledRegion(scaledWidth, scaledHeight, region);
        }

        var alpha = MaskOps.SampleOnMonitor(mask, fill, key.Box);
        var wallpaper = KeepDiagnostics ? (byte[])pixels.Clone() : null;
        for (var i = 0; i < alpha.Length; i++)
        {
            int a = alpha[i], p = i * 4;
            pixels[p] = (byte)(((pixels[p] * a) + 127) / 255);
            pixels[p + 1] = (byte)(((pixels[p + 1] * a) + 127) / 255);
            pixels[p + 2] = (byte)(((pixels[p + 2] * a) + 127) / 255);
            pixels[p + 3] = (byte)(((pixels[p + 3] * a) + 127) / 255);
        }

        if (_state != state)
        {
            return; // o estado mudou enquanto montava
        }

        _log.Info(Component, $"recorte {key.Box.Width}x{key.Box.Height} em ({key.Box.X},{key.Box.Y}) pronto em {watch.ElapsedMilliseconds} ms");
        CutoutReady?.Invoke(new Cutout(key, pixels, wallpaper, KeepDiagnostics ? alpha : null));
    }

    // ---------------- Publicação ----------------

    private void PublishOff(string? hash, string? path, DepthOffReason reason, string? detail = null)
    {
        if (_state is { Status: DepthStatus.Off } current && current.Hash == hash && current.OffReason == reason)
        {
            return;
        }

        _log.Info(Component, $"{(hash is null ? "wallpaper" : Short(hash))}: efeito desligado ({reason.Code()}{(detail is null ? "" : $"; {detail}")})");
        Publish(new DepthState { Status = DepthStatus.Off, Hash = hash, ImagePath = path, OffReason = reason });
        if (hash is not null && reason.ShowsNotice())
        {
            NotifyOnce(hash, reason);
        }
    }

    // F2-41: um aviso por wallpaper, lembrado em settings.json (depthNoticeShown).
    private void NotifyOnce(string hash, DepthOffReason reason)
    {
        if (_settings.Current.Wallpapers.TryGetValue(hash, out var saved) && saved.DepthNoticeShown)
        {
            return;
        }

        try
        {
            _settings.Update(s => s with
            {
                Wallpapers = s.Wallpapers.SetItem(hash,
                    (s.Wallpapers.GetValueOrDefault(hash) ?? new WallpaperSettings()) with { DepthNoticeShown = true }),
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn(Component, "não foi possível guardar que o aviso foi mostrado", ex);
        }

        NoticeRequested?.Invoke(reason);
    }

    private void Publish(DepthState state)
    {
        if (state.Hash != _state.Hash || state.Status != _state.Status)
        {
            _cutoutAccepted = null; // recorte antigo não vale mais; aceita novos pedidos
        }

        _state = state;
        StateChanged?.Invoke(state);
    }

    private static string Short(string hash) => hash.Length > 12 ? hash[..12] : hash;

    public void Dispose()
    {
        if (_stopping)
        {
            return;
        }

        _stopping = true;
        _watcher?.Dispose();
        _wake.Set();
        if (_worker.IsAlive && !_worker.Join(TimeSpan.FromSeconds(2)))
        {
            _log.Warn(Component, "a thread de profundidade não terminou a tempo");
        }

        _wake.Dispose();
    }
}
