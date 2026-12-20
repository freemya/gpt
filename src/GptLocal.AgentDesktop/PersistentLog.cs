using System.Text;

namespace GptLocal.AgentDesktop;

/// <summary>
/// Lightweight daily log: important events are flushed to disk immediately;
/// routine progress is buffered and flushed only while dirty, every two seconds.
/// </summary>
internal sealed class PersistentLog : IDisposable
{
    private const long MaxFileBytes = 2 * 1024 * 1024;
    private const int RetentionDays = 30;
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly object gate = new();
    private readonly System.Threading.Timer flushTimer;
    private FileStream? stream;
    private StreamWriter? writer;
    private string? activePath;
    private long activeBytes;
    private bool dirty;
    private bool disposed;
    private Exception? pendingFlushError;

    public string DirectoryPath { get; } = Path.Combine(@"D:\GPTLocalAgentData", "Logs");

    public PersistentLog()
    {
        if (!Directory.Exists(@"D:\"))
            throw new IOException("D 盘不可用，无法建立持久化日志；不会改用 C 盘。");
        Directory.CreateDirectory(DirectoryPath);
        EnsureNotReparsePoint(DirectoryPath);
        CleanupOldLogs();
        flushTimer = new System.Threading.Timer(_ => FlushBuffered(), null,
            TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(2));
    }

    public void Append(string message, bool durable)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            if (pendingFlushError is not null)
                throw new IOException("此前的日志刷新失败，日志保存目前不可靠。", pendingFlushError);

            string line = $"{DateTimeOffset.Now:yyyy-MM-dd'T'HH:mm:ss.fffzzz}\t{(durable ? "EVENT" : "INFO")}\t{Sanitize(message)}";
            int lineBytes = Utf8NoBom.GetByteCount(line) + Environment.NewLine.Length;
            EnsureWriter(lineBytes);
            writer!.WriteLine(line);
            activeBytes += lineBytes;
            dirty = true;
            if (durable) FlushCore(true);
        }
    }

    public string ReadRecentLines(int maxLines)
    {
        lock (gate)
        {
            string path = Path.Combine(DirectoryPath, DateTime.Now.ToString("yyyy-MM-dd") + ".log");
            if (!File.Exists(path)) return "";
            try
            {
                return string.Join(Environment.NewLine,
                    File.ReadLines(path, Utf8NoBom).TakeLast(Math.Clamp(maxLines, 1, 1000)).Select(x =>
                    {
                        int first = x.IndexOf('\t');
                        int second = first < 0 ? -1 : x.IndexOf('\t', first + 1);
                        return second < 0 ? x : $"[{x[..first]}]  {x[(second + 1)..]}";
                    }));
            }
            catch (IOException) { return "读取当天日志失败；原日志文件已保留。"; }
        }
    }

    private void EnsureWriter(int incomingBytes)
    {
        string date = DateTime.Now.ToString("yyyy-MM-dd");
        bool sameDay = activePath is not null &&
            Path.GetFileName(activePath).StartsWith(date, StringComparison.Ordinal);
        if (sameDay && activeBytes + incomingBytes <= MaxFileBytes) return;

        FlushCore(true);
        writer?.Dispose();
        stream?.Dispose();
        writer = null;
        stream = null;

        string path = Path.Combine(DirectoryPath, date + ".log");
        if (File.Exists(path) && new FileInfo(path).Length + incomingBytes > MaxFileBytes)
        {
            int part = 2;
            do { path = Path.Combine(DirectoryPath, $"{date}-{part++}.log"); }
            while (File.Exists(path) && new FileInfo(path).Length + incomingBytes > MaxFileBytes);
        }
        stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read,
            4096, FileOptions.SequentialScan);
        writer = new StreamWriter(stream, Utf8NoBom, 4096, leaveOpen: true);
        activePath = path;
        activeBytes = stream.Length;
    }

    private void FlushBuffered()
    {
        lock (gate)
        {
            if (disposed || !dirty) return;
            try { FlushCore(false); }
            catch (Exception ex) { pendingFlushError = ex; }
        }
    }

    private void FlushCore(bool durable)
    {
        if (!dirty || writer is null || stream is null) return;
        writer.Flush();
        if (durable) stream.Flush(true);
        dirty = false;
    }

    private void CleanupOldLogs()
    {
        DateTime cutoff = DateTime.Now.Date.AddDays(-RetentionDays);
        foreach (string file in Directory.EnumerateFiles(DirectoryPath, "*.log"))
        {
            string name = Path.GetFileNameWithoutExtension(file);
            string datePart = name.Length >= 10 ? name[..10] : "";
            if (DateTime.TryParseExact(datePart, "yyyy-MM-dd",
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out DateTime date) && date < cutoff)
            {
                try { File.Delete(file); } catch { /* retain logs if cleanup is blocked */ }
            }
        }
    }

    private static void EnsureNotReparsePoint(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("日志目录不能位于 junction 或符号链接中。");
    }

    private static string Sanitize(string value) =>
        value.Replace("\r", " ").Replace("\n", " ").Replace("\0", "");

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            flushTimer.Dispose();
            try { FlushCore(true); }
            finally
            {
                disposed = true;
                writer?.Dispose();
                stream?.Dispose();
            }
        }
    }
}
