using System.Collections.Concurrent;
using System.Globalization;
using DuckOut.Core;

namespace DuckOut.Infrastructure;

/// <summary>
/// Daily rolling log (duckout-yyyyMMdd.log), kept for <see cref="RetainDays"/> days. Lines are queued and
/// written on a background thread so logging never adds latency to a hide.
/// </summary>
internal sealed class FileLog : ILog, IDisposable
{
    public const int RetainDays = 14;

    private readonly BlockingCollection<(DateTime At, string Line)> _queue = new(boundedCapacity: 10_000);
    private readonly Thread _writer;
    private readonly string _directory;

    public FileLog(string directory)
    {
        _directory = directory;
        Directory.CreateDirectory(directory);
        PurgeOldFiles();
        _writer = new Thread(WriteLoop) { IsBackground = true, Name = "DuckOut log" };
        _writer.Start();
    }

    public string CurrentFile => PathFor(DateTime.Now);

    public void Info(string message) => Enqueue("INFO ", message);

    public void Warn(string message) => Enqueue("WARN ", message);

    public void Error(string message, Exception? exception = null) =>
        Enqueue("ERROR", exception is null ? message : $"{message}{Environment.NewLine}{exception}");

    public void Dispose()
    {
        _queue.CompleteAdding();
        _writer.Join(TimeSpan.FromSeconds(2));
        _queue.Dispose();
    }

    private void Enqueue(string level, string message)
    {
        var now = DateTime.Now;
        string line = string.Create(CultureInfo.InvariantCulture,
            $"{now:yyyy-MM-dd HH:mm:ss.fff} {level} [{Environment.CurrentManagedThreadId,2}] {message}");
        try
        {
            _queue.TryAdd((now, line));
        }
        catch (InvalidOperationException)
        {
            // Disposed.
        }
    }

    private void WriteLoop()
    {
        foreach (var (at, line) in _queue.GetConsumingEnumerable())
        {
            try
            {
                File.AppendAllText(PathFor(at), line + Environment.NewLine);
            }
            catch (IOException)
            {
                // Logging must never take DuckOut down.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    private string PathFor(DateTime day) =>
        Path.Combine(_directory, $"duckout-{day.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log");

    private void PurgeOldFiles()
    {
        var cutoff = DateTime.Now.Date.AddDays(-RetainDays);
        foreach (var file in Directory.EnumerateFiles(_directory, "duckout-*.log"))
        {
            try
            {
                if (File.GetLastWriteTime(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }
}

/// <summary>Log to a console/text writer (used by --status).</summary>
internal sealed class TextWriterLog(TextWriter writer) : ILog
{
    public void Info(string message) => writer.WriteLine($"  [log] {message}");

    public void Warn(string message) => writer.WriteLine($"  [warn] {message}");

    public void Error(string message, Exception? exception = null) =>
        writer.WriteLine($"  [error] {message}{(exception is null ? "" : " " + exception.Message)}");
}
