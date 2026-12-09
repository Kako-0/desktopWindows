namespace DepthClockWin.Core.Logging;

/// <summary>NF-31: níveis do log.</summary>
public enum LogLevel
{
    Info,
    Warn,
    Error,
}

public interface ILog
{
    void Write(LogLevel level, string component, string message, Exception? exception = null);
}

public static class LogExtensions
{
    public static void Info(this ILog log, string component, string message) =>
        log.Write(LogLevel.Info, component, message);

    public static void Warn(this ILog log, string component, string message, Exception? exception = null) =>
        log.Write(LogLevel.Warn, component, message, exception);

    public static void Error(this ILog log, string component, string message, Exception? exception = null) =>
        log.Write(LogLevel.Error, component, message, exception);
}

public sealed class NullLog : ILog
{
    public static readonly NullLog Instance = new();

    public void Write(LogLevel level, string component, string message, Exception? exception = null)
    {
    }
}
