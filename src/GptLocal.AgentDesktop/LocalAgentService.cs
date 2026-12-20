using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace GptLocal.AgentDesktop;

internal sealed class LocalAgentService
{
    private const int MinChunk = 4096;
    private const int MaxChunk = 131072;
    private const string RequiredDriveRoot = @"D:\";
    private readonly string stateDir = @"D:\GPTLocalAgentData";
    private int chunk = 32768;

    public static string WebViewProfilePath => Path.Combine(@"D:\GPTLocalAgentData", "WebView2");
    public string Root { get; private set; } = @"D:\GPT";

    public LocalAgentService()
    {
        EnsureDDrive();
        Directory.CreateDirectory(stateDir);
        EnsureNoReparsePoints(RequiredDriveRoot, stateDir);
        Directory.CreateDirectory(WebViewProfilePath);
        EnsureNoReparsePoints(RequiredDriveRoot, WebViewProfilePath);
        string settingsPath = Path.Combine(stateDir, "settings.json");
        try
        {
            var n = JsonNode.Parse(File.ReadAllText(settingsPath));
            var configuredRoot = n?["root"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(configuredRoot))
            {
                string candidate = ValidateDPath(configuredRoot);
                if (Directory.Exists(candidate)) Root = candidate;
            }
            chunk = Math.Clamp(n?["chunk_bytes"]?.GetValue<int>() ?? chunk, MinChunk, MaxChunk);
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
        catch (JsonException) { }
        Directory.CreateDirectory(Root);
        EnsureNoReparsePoints(RequiredDriveRoot, Root);
    }

    private static void EnsureDDrive()
    {
        if (!Directory.Exists(RequiredDriveRoot))
            throw new InvalidOperationException("安全要求：D 盘不可用，程序已停止初始化；不会把数据写入 C 盘或其他盘符。");
    }

    private static string ValidateDPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("工作目录不能为空。");

        string full = Path.GetFullPath(path);
        if (!full.StartsWith(RequiredDriveRoot, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("安全策略：本地助手只允许访问 D 盘路径。");
        string privateDataRoot = @"D:\GPTLocalAgentData";
        if (full.Equals(privateDataRoot, StringComparison.OrdinalIgnoreCase) ||
            full.StartsWith(privateDataRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("不能把程序自身数据目录设为工作目录。");
        return full.Equals(RequiredDriveRoot, StringComparison.OrdinalIgnoreCase)
            ? RequiredDriveRoot
            : full.TrimEnd(Path.DirectorySeparatorChar);
    }

    public void SetRoot(string path)
    {
        string validated = ValidateDPath(path);
        Directory.CreateDirectory(validated);
        EnsureNoReparsePoints(RequiredDriveRoot, validated);
        Root = validated;
        Save();
    }

    private void Save()
    {
        EnsureDDrive();
        Directory.CreateDirectory(stateDir);
        EnsureNoReparsePoints(RequiredDriveRoot, stateDir);
        string tmp = Path.Combine(stateDir, "settings.json.tmp");
        File.WriteAllText(tmp, JsonSerializer.Serialize(new { root = Root, chunk_bytes = chunk }), new UTF8Encoding(false));
        string target = Path.Combine(stateDir, "settings.json");
        if (File.Exists(target)) File.Replace(tmp, target, null);
        else File.Move(tmp, target);
    }

    public string Protocol => "你是 ChatGPT 网页中的电脑协作助手。本地工作根目录：" + Root + @"
协议：protocol 固定为 gpt-local-agent，version 固定为 1；每个任务必须提供唯一 task_id（建议 UUID）。
当需要本机操作时，输出独立代码块，语言标记 local-agent-task，内容为单个 JSON 对象。
每个任务必须包含 protocol、version、task_id、type 四个字段。
支持：
list_directory: {""protocol"":""gpt-local-agent"",""version"":1,""task_id"":""UUID"",""type"":""list_directory"",""path"":""相对路径""}
read_file: {""protocol"":""gpt-local-agent"",""version"":1,""task_id"":""UUID"",""type"":""read_file"",""path"":""相对路径"",""offset"":0,""max_bytes"":32768}
write_file: {""protocol"":""gpt-local-agent"",""version"":1,""task_id"":""UUID"",""type"":""write_file"",""path"":""相对路径"",""content"":""文本"",""overwrite"":true}
只能使用 D 盘工作根目录内的相对路径。大文件读取按 UTF-8 字节偏移分段，按返回的 next_offset 继续。
写入必须用户确认，覆盖前自动备份。当前版本暂不开放任意 CMD/PowerShell 执行。一次只下发一个任务，等待任务真实结果后再继续。";

    private string Safe(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath))
            throw new InvalidOperationException("只允许工作目录内的相对路径。");

        string full = Path.GetFullPath(Path.Combine(Root, relativePath));
        string prefix = Root.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!full.Equals(Root, StringComparison.OrdinalIgnoreCase) &&
            !full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("路径越过已授权工作目录。");

        EnsureNoReparsePoints(RequiredDriveRoot, full);
        return full;
    }

    private static void EnsureNoReparsePoints(string root, string target)
    {
        if ((File.GetAttributes(root) & FileAttributes.ReparsePoint) != 0)
            throw new InvalidOperationException("工作目录不能是 junction 或符号链接。");

        string relative = Path.GetRelativePath(root, target);
        string current = root;
        foreach (string part in relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (part is "" or ".") continue;
            current = Path.Combine(current, part);
            if (File.Exists(current) || Directory.Exists(current))
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidOperationException("路径包含 junction 或符号链接，操作已阻止。");
            }
        }
    }

    public async Task<string> RunAsync(JsonObject task, Func<string, bool> confirm, CancellationToken cancellationToken)
    {
        string type = task["type"]?.GetValue<string>() ?? "";
        string relativePath = task["path"]?.GetValue<string>() ?? "";

        if (type is "run_cmd" or "run_powershell")
            return JsonSerializer.Serialize(new { ok = false, code = "SHELL_DISABLED", message = "安全保护：任意 CMD/PowerShell 执行暂未开放，避免绕过 D 盘工作区限制。" });

        if (type == "list_directory")
        {
            string directory = Safe(relativePath);
            if (!Directory.Exists(directory)) return JsonSerializer.Serialize(new { ok = false, code = "NOT_FOUND", message = "目录不存在" });
            var items = Directory.EnumerateFileSystemEntries(directory).Take(300)
                .Select(p => new
                {
                    name = Path.GetFileName(p),
                    kind = Directory.Exists(p) ? "directory" : "file",
                    bytes = File.Exists(p) ? new FileInfo(p).Length : (long?)null
                });
            return JsonSerializer.Serialize(new { ok = true, path = relativePath, items });
        }

        if (type == "read_file")
        {
            string file = Safe(relativePath);
            if (!File.Exists(file)) return JsonSerializer.Serialize(new { ok = false, code = "NOT_FOUND", message = "文件不存在" });
            var info = new FileInfo(file);
            long offset = task["offset"]?.GetValue<long>() ?? 0;
            if (offset < 0 || offset > info.Length)
                return JsonSerializer.Serialize(new { ok = false, code = "INVALID_OFFSET", message = "offset 超出文件范围" });

            int requested = Math.Clamp(task["max_bytes"]?.GetValue<int>() ?? chunk, MinChunk, MaxChunk);
            byte[] data = new byte[(int)Math.Min(requested, info.Length - offset)];
            await using (var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                stream.Position = offset;
                int read = await stream.ReadAsync(data, cancellationToken);
                if (read != data.Length) Array.Resize(ref data, read);
            }

            string decoded;
            while (true)
            {
                try { decoded = new UTF8Encoding(false, true).GetString(data); break; }
                catch (DecoderFallbackException) when (data.Length > 0) { Array.Resize(ref data, data.Length - 1); }
            }

            long nextOffset = offset + data.Length;
            return JsonSerializer.Serialize(new
            {
                ok = true, path = relativePath, file_bytes = info.Length, offset,
                bytes_read = data.Length, next_offset = nextOffset,
                eof = nextOffset >= info.Length, content = decoded
            });
        }

        if (type == "write_file")
        {
            string file = Safe(relativePath);
            string content = task["content"]?.GetValue<string>() ?? "";
            bool overwrite = task["overwrite"]?.GetValue<bool>() ?? false;
            byte[] bytes = new UTF8Encoding(false).GetBytes(content);
            if (bytes.Length > 1048576)
                return JsonSerializer.Serialize(new { ok = false, code = "CHUNK_REQUIRED", message = "单次写入上限 1 MB；请先拆分内容，分段写入功能将在下一阶段启用。" });
            if (File.Exists(file) && !overwrite)
                return JsonSerializer.Serialize(new { ok = false, code = "OVERWRITE_REQUIRED", message = "目标文件已存在，必须明确 overwrite=true。" });
            if (!confirm($"写入文件：{file}\n字节数：{bytes.Length}\n覆盖前会创建备份。"))
                return JsonSerializer.Serialize(new { ok = false, code = "USER_CANCELLED", message = "用户取消写入" });

            string parent = Path.GetDirectoryName(file)!;
            Directory.CreateDirectory(parent);
            EnsureNoReparsePoints(Root, file);
            bool backupCreated = false;
            if (File.Exists(file))
            {
                string backup = file + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                File.Copy(file, backup, false);
                backupCreated = true;
            }

            string temporary = file + ".tmp-" + Guid.NewGuid().ToString("N");
            try
            {
                await File.WriteAllBytesAsync(temporary, bytes, cancellationToken);
                if (File.Exists(file)) File.Replace(temporary, file, null);
                else File.Move(temporary, file);
            }
            finally
            {
                if (File.Exists(temporary)) File.Delete(temporary);
            }

            string hash = Convert.ToHexString(SHA256.HashData(bytes));
            return JsonSerializer.Serialize(new { ok = true, path = relativePath, bytes_written = bytes.Length, sha256 = hash, backup_created = backupCreated });
        }

        return JsonSerializer.Serialize(new { ok = false, code = "UNSUPPORTED_TASK", message = "不支持的任务类型：" + type });
    }
}