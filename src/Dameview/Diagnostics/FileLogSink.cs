using System.Globalization;
using System.Text;

namespace Dameview.Diagnostics;

internal sealed class FileLogSink : IDisposable
{
    private const int RetentionDays = 7;
    private static readonly TimeSpan FlushDelay = TimeSpan.FromSeconds(1);
    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly object _sync = new();
    private readonly string _directory;
    private readonly string _filePrefix;
    private readonly string _fileExtension;
    private List<string> _pending = [];
    private Thread? _writer;
    private bool _disposed;

    internal FileLogSink(string path)
    {
        string fullPath = Path.GetFullPath(path);
        _directory = Path.GetDirectoryName(fullPath)!;
        _filePrefix = Path.GetFileNameWithoutExtension(fullPath);
        _fileExtension = Path.GetExtension(fullPath);
    }

    internal void Write(string entry)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _pending.Add(entry);
            if (_writer is null)
            {
                _writer = new Thread(WriteLoop) { IsBackground = true, Name = "Dameview log writer" };
                _writer.Start();
            }
            else if (_pending.Count == 1)
            {
                Monitor.Pulse(_sync);
            }
        }
    }

    public void Dispose()
    {
        Thread? writer;
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            writer = _writer;
            Monitor.Pulse(_sync);
        }

        writer?.Join();
    }

    private void WriteLoop()
    {
        using var writeMutex = new Mutex(initiallyOwned: false, "Local\\DameviewLog");
        DateTime lastCleanupDate = default;
        List<string> batch = [];
        try
        {
            while (true)
            {
                lock (_sync)
                {
                    while (_pending.Count == 0 && !_disposed)
                    {
                        Monitor.Wait(_sync);
                    }

                    if (_pending.Count == 0)
                    {
                        return;
                    }

                    if (!_disposed)
                    {
                        Monitor.Wait(_sync, FlushDelay);
                    }

                    (_pending, batch) = (batch, _pending);
                }

                WriteBatch(batch, writeMutex, ref lastCleanupDate);
                batch.Clear();
            }
        }
        catch
        {
            // Logging must not escape from its background thread.
        }
    }

    private void WriteBatch(List<string> entries, Mutex writeMutex, ref DateTime lastCleanupDate)
    {
        try
        {
            writeMutex.WaitOne();
        }
        catch (AbandonedMutexException)
        {
        }

        try
        {
            DateTime date = DateTime.Today;
            Directory.CreateDirectory(_directory);
            string dailyPath = Path.Combine(_directory, $"{_filePrefix}-{date:yyyy-MM-dd}{_fileExtension}");
            using (var stream = new FileStream(dailyPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite))
            using (var writer = new StreamWriter(stream, Utf8NoBom))
            {
                foreach (string entry in entries)
                {
                    writer.WriteLine(entry);
                }
            }

            if (date != lastCleanupDate)
            {
                lastCleanupDate = date;
                DeleteExpiredFiles(date);
            }
        }
        catch
        {
            // Logging must not affect the application.
        }
        finally
        {
            writeMutex.ReleaseMutex();
        }
    }

    private void DeleteExpiredFiles(DateTime currentDate)
    {
        DateTime firstRetainedDate = currentDate.Date.AddDays(-(RetentionDays - 1));
        string searchPattern = $"{_filePrefix}-*{_fileExtension}";
        try
        {
            foreach (string path in Directory.EnumerateFiles(_directory, searchPattern))
            {
                string fileName = Path.GetFileNameWithoutExtension(path);
                string dateText = fileName[(_filePrefix.Length + 1)..];
                if (DateTime.TryParseExact(
                        dateText,
                        "yyyy-MM-dd",
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.None,
                        out DateTime fileDate)
                    && fileDate.Date < firstRetainedDate)
                {
                    try
                    {
                        File.Delete(path);
                    }
                    catch
                    {
                    }
                }
            }
        }
        catch
        {
        }
    }
}
