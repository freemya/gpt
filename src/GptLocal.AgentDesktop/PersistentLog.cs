using System.Text;

namespace GptLocal.AgentDesktop;

/// <summary>
/// Cross-process safe daily log. Each append opens the file briefly and uses a
/// named mutex so multiple application instances cannot hold conflicting handles.
/// </summary>
internal sealed class PersistentLog : IDisposable
{
    private const long MaxFileBytes = 2 * 1024 * 1024;
    private const int RetentionDays = 30;
    private static readonly UTF8Encoding Utf8NoBom = new(false);
    private readonly object gate = new();
    private readonly Mutex processMutex = new(false, @"Local\\GPTLocalAgent-DailyLog-v2");
    private bool disposed;

    public string DirectoryPath { get; } = Path.Combine(@"D:\GPTLocalAgentData", "Logs");

    public PersistentLog()
    {
        if (!Directory.Exists(@"D:\"))
            throw new IOException("D 盘不可用，无法建立持久化日志；不会改用 C 盘。");
        Directory.CreateDirectory(DirectoryPath);
        EnsureNotReparsePoint(DirectoryPath);
        CleanupOldLogs();
    }

    public void Append(string message, bool durable)
    {
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            bool ownsMutex = false;
            try
            {
                try { ownsMutex = processMutex.WaitOne(TimeSpan.FromSeconds(5)); }
                catch (AbandonedMutexException) { ownsMutex = true; }
                if (!ownsMutex) throw new IOException("等待日志写入锁超时；日志文件可能正被其他程序占用。");

                string line = $"{DateTimeOffset.Now:yyyy-MM-dd'T'HH:mm:ss.fffzzz}\t{(durable ? "EVENT" : "INFO")}\t{Sanitize(message)}{Environment.NewLine}";
                byte[] bytes = Utf8NoBom.GetBytes(line);
                string path = GetWritablePath(bytes.Length);
                using var stream = new FileStream(path, FileMode.Append, FileAccess.Write,
                    FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(durable);
            }
            finally
            {
                if (ownsMutex) processMutex.ReleaseMutex();
            }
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
                bool ownsMutex = false;
                try
                {
                    try { ownsMutex = processMutex.WaitOne(TimeSpan.FromSeconds(3)); }
                    catch (AbandonedMutexException) { ownsMutex = true; }
                    if (!ownsMutex) throw new IOException("等待日志读取锁超时。");

                    using var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete, 4096, FileOptions.SequentialScan);
                    using var reader = new StreamReader(stream, Utf8NoBom, true);
                    var lines = new Queue<string>();
                    int limit = Math.Clamp(maxLines, 1, 1000);
                    string? line;
                    while ((line = reader.ReadLine()) is not null)
                    {
                        if (lines.Count == limit) lines.Dequeue();
                        lines.Enqueue(FormatLine(line));
                    }
                    return string.Join(Environment.NewLine, lines);
                }
                finally
                {
                    if (ownsMutex) processMutex.ReleaseMutex();
                }
            }
            catch (IOException ex)
            {
                return $"读取当天日志失败（{ex.GetType().Name}）：{ex.Message}\r\n原日志文件已保留。";
            }
            catch (UnauthorizedAccessException ex)
            {
                return $"读取当天日志失败（{ex.GetType().Name}）：{ex.Message}\r\n原日志文件已保留。";
            }
        }
    }

    private string GetWritablePath(int incomingBytes)
    {
        string date = DateTime.Now.ToString("yyyy-MM-dd");
        string path = Path.Combine(DirectoryPath, date + ".log");
        if (File.Exists(path) && new FileInfo(path).Length + incomingBytes > MaxFileBytes)
        {
            int part = 2;
            do
            {
                path = Path.Combine(DirectoryPath, $"{date}-{part++}.log");
            } while (File.Exists(path) && new FileInfo(path).Length + incomingBytes > MaxFileBytes);
        }
        return path;
    }

    private static string FormatLine(string line)
    {
        int first = line.IndexOf('\t');
        int second = first < 0 ? -1 : line.IndexOf('\t', first + 1);
        return second < 0 ? line : $"[{line[..first]}]  {line[(second + 1)..]}";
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
            disposed = true;
            processMutex.Dispose();
        }
    }
}
