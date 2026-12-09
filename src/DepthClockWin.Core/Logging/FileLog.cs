using System.Globalization;
using System.Text;
using System.Threading.Channels;

namespace DepthClockWin.Core.Logging;

/// <summary>
/// Log de texto diário (NF-30..NF-32): <c>logs\depthclock-YYYYMMDD.log</c>, uma entrada por linha,
/// com horário, nível e componente; mantém os últimos <see cref="RetentionDays"/> dias.
/// <para>
/// <see cref="Write"/> só enfileira: a gravação em disco acontece numa task de background,
/// para que a thread do overlay nunca espere por I/O (NF-07).
/// </para>
/// </summary>
public sealed class FileLog : ILog, IDisposable
{
    public const int RetentionDays = 7;
    private const string FilePrefix = "depthclock-";
    private const string FileExtension = ".log";

    private readonly string _directory;
    private readonly Func<DateTime> _now;
    private readonly Channel<string> _queue = Channel.CreateUnbounded<string>(
        new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _writer;
    private DateOnly _lastPrunedDay;

    public FileLog(string directory, Func<DateTime>? now = null)
    {
        _directory = directory;
        _now = now ?? (() => DateTime.Now);
        _writer = Task.Run(WriteLoopAsync);
    }

    public void Write(LogLevel level, string component, string message, Exception? exception = null)
    {
        _queue.Writer.TryWrite(Format(_now(), level, component, message, exception));
    }

    internal static string Format(DateTime time, LogLevel level, string component, string message, Exception? exception)
    {
        var line = new StringBuilder()
            .Append(time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
            .Append(' ')
            .Append(level switch { LogLevel.Info => "INFO ", LogLevel.Warn => "WARN ", _ => "ERROR" })
            .Append(" [").Append(component).Append("] ")
            .Append(OneLine(message));

        if (exception is not null)
        {
            line.Append(" | ").Append(exception.GetType().Name).Append(": ").Append(OneLine(exception.Message));
        }

        return line.ToString();
    }

    internal static string FileNameFor(DateOnly day) =>
        FilePrefix + day.ToString("yyyyMMdd", CultureInfo.InvariantCulture) + FileExtension;

    /// <summary>Apaga arquivos de log com data anterior a <c>today - (RetentionDays - 1)</c>.</summary>
    internal static void Prune(string directory, DateOnly today)
    {
        var oldestKept = today.AddDays(-(RetentionDays - 1));
        foreach (var file in Directory.EnumerateFiles(directory, FilePrefix + "*" + FileExtension))
        {
            var stamp = Path.GetFileNameWithoutExtension(file)[FilePrefix.Length..];
            if (DateOnly.TryParseExact(stamp, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day)
                && day < oldestKept)
            {
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    private async Task WriteLoopAsync()
    {
        var reader = _queue.Reader;
        while (await reader.WaitToReadAsync().ConfigureAwait(false))
        {
            var today = DateOnly.FromDateTime(_now());
            var batch = new StringBuilder();
            while (reader.TryRead(out var line))
            {
                batch.Append(line).Append(Environment.NewLine);
            }

            try
            {
                Directory.CreateDirectory(_directory);
                if (today != _lastPrunedDay)
                {
                    Prune(_directory, today);
                    _lastPrunedDay = today;
                }

                await File.AppendAllTextAsync(Path.Combine(_directory, FileNameFor(today)), batch.ToString())
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Log é melhor esforço: falhar em gravar nunca derruba o app (NF-10).
            }
        }
    }

    private static string OneLine(string text) =>
        text.Replace("\r", " ", StringComparison.Ordinal).Replace("\n", " ", StringComparison.Ordinal);

    /// <summary>Esvazia a fila e espera a gravação terminar.</summary>
    public void Dispose()
    {
        _queue.Writer.TryComplete();
        _writer.Wait(TimeSpan.FromSeconds(2));
    }
}
