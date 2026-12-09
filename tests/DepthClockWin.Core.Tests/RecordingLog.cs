using DepthClockWin.Core.Logging;

namespace DepthClockWin.Core.Tests;

internal sealed class RecordingLog : ILog
{
    public List<(LogLevel Level, string Component, string Message)> Entries { get; } = [];

    public void Write(LogLevel level, string component, string message, Exception? exception = null) =>
        Entries.Add((level, component, message));
}
