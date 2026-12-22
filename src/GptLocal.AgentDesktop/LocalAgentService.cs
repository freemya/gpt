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
D 盘授权工作目录内的写入自动执行；覆盖必须明确 overwrite=true，覆盖前自动备份。当前版本暂不开放任意 CMD/PowerShell 执行。
桌面控制任务：
desktop_info: 获取屏幕范围、鼠标位置和当前前台窗口。
list_windows: 列出可见窗口标题、PID 和 HWND。
activate_window: {""window_title"":""窗口标题关键字""}
click: {""window_title"":""目标窗口标题关键字"",""x"":500,""y"":300,""button"":""left""}；button 只允许 left/right。
double_click: 与 click 相同，执行两次指定按键点击。
type_text: {""window_title"":""目标窗口标题关键字"",""text"":""要输入的文字""}；最多 4000 字符。
press_key_combo: {""window_title"":""目标窗口标题关键字"",""keys"":""CTRL+S""}
move_mouse: {""window_title"":""目标窗口标题关键字"",""x"":500,""y"":300}
scroll: {""window_title"":""目标窗口标题关键字"",""x"":500,""y"":300,""delta"":120}
drag: {""window_title"":""目标窗口标题关键字"",""from_x"":100,""from_y"":100,""to_x"":300,""to_y"":300,""button"":""left""}
auto_click: {""window_title"":""目标窗口标题关键字"",""x"":500,""y"":300,""click_mode"":""left"",""interval_ms"":1000,""count"":10}
list_processes: 列出当前进程名称和 PID。
所有键鼠输入必须指定目标窗口标题并先尝试激活；鼠标循环会在目标窗口失去前台时停止。auto_click 的 interval_ms 只允许 500/1000/5000/10000，count 只允许 10/100/0（持续），click_mode 只允许 left/right/double。点击设置由本地助手界面选项决定，暂停会在下一次点击前生效，急停会立即取消。坐标使用虚拟桌面绝对坐标。";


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

    public async Task<string> RunAsync(JsonObject task, Func<string, bool> confirm, CancellationToken cancellationToken, Func<CancellationToken, Task>? waitIfPaused = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string type = task["type"]?.GetValue<string>() ?? "";
        string relativePath = task["path"]?.GetValue<string>() ?? "";

        if (type is "run_cmd" or "run_powershell")
            return JsonSerializer.Serialize(new { ok = false, code = "SHELL_DISABLED", message = "安全保护：任意 CMD/PowerShell 执行暂未开放，避免绕过 D 盘工作区限制。" });

        if (type == "desktop_info")
            return JsonSerializer.Serialize(new { ok = true, info = GptLocal.Desktop.DesktopAutomationTools.DesktopInfo() });

        if (type == "list_windows")
            return JsonSerializer.Serialize(new { ok = true, windows = GptLocal.Desktop.WindowsControl.ListWindows() });

        if (type == "list_processes")
            return JsonSerializer.Serialize(new { ok = true, processes = GptLocal.Desktop.WindowsControl.ListProcesses() });

        if (type == "activate_window")
        {
            string title = task["window_title"]?.GetValue<string>() ?? "";
            if (string.IsNullOrWhiteSpace(title))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_TITLE_REQUIRED", message = "必须提供目标窗口标题关键字。" });
            string activation = GptLocal.Desktop.WindowsControl.ActivateWindow(title);
            return JsonSerializer.Serialize(new { ok = activation.StartsWith("已切换到窗口：", StringComparison.Ordinal), result = activation });
        }

        if (type is "click" or "double_click" or "type_text" or "press_key_combo")
        {
            string title = task["window_title"]?.GetValue<string>() ?? "";
            if (string.IsNullOrWhiteSpace(title))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_TITLE_REQUIRED", message = "键鼠操作必须提供 window_title，避免误操作其他窗口。" });

            string activation = GptLocal.Desktop.WindowsControl.ActivateWindow(title);
            if (!activation.StartsWith("已切换到窗口：", StringComparison.Ordinal))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_ACTIVATION_FAILED", message = activation });

            string targetTitle = activation["已切换到窗口：".Length..];
            await Task.Delay(250, cancellationToken);
            if (!GptLocal.Desktop.WindowsControl.IsForegroundWindow(targetTitle))
                return JsonSerializer.Serialize(new { ok = false, code = "TARGET_WINDOW_LOST", message = "目标窗口在操作前失去前台，已停止输入。" });
            if (type == "type_text")
            {
                string input = task["text"]?.GetValue<string>() ?? "";
                string result = await Task.Run(
                    () => GptLocal.Desktop.WindowsControl.TypeText(input, cancellationToken),
                    CancellationToken.None);
                return JsonSerializer.Serialize(new
                {
                    ok = result.StartsWith("已输入 ", StringComparison.Ordinal),
                    code = result.StartsWith("已输入 ", StringComparison.Ordinal) ? null : "TEXT_INPUT_FAILED",
                    result, target_window = targetTitle, characters = input.Length
                });
            }
            if (type == "press_key_combo")
            {
                string keys = task["keys"]?.GetValue<string>() ?? "";
                string result = GptLocal.Desktop.DesktopAutomationTools.PressKeyCombo(keys);
                return JsonSerializer.Serialize(new { ok = result.StartsWith("已发送快捷键：", StringComparison.Ordinal), result, target_window = targetTitle, keys });
            }

            int x = task["x"]?.GetValue<int>() ?? -1;
            int y = task["y"]?.GetValue<int>() ?? -1;
            string button = task["button"]?.GetValue<string>() ?? "left";
            if (button is not ("left" or "right"))
                return JsonSerializer.Serialize(new { ok = false, code = "INVALID_MOUSE_BUTTON", message = "button 只允许 left 或 right。" });

            cancellationToken.ThrowIfCancellationRequested();
            string firstClick = GptLocal.Desktop.WindowsControl.Click(x, y, button);
            if (type == "double_click")
            {
                await Task.Delay(120, cancellationToken);
                string secondClick = GptLocal.Desktop.WindowsControl.Click(x, y, button);
                bool doubleClickOk = firstClick.StartsWith("已执行", StringComparison.Ordinal) &&
                    secondClick.StartsWith("已执行", StringComparison.Ordinal);
                return JsonSerializer.Serialize(new { ok = doubleClickOk, first = firstClick, second = secondClick, target_window = targetTitle, x, y, button });
            }
            return JsonSerializer.Serialize(new { ok = firstClick.StartsWith("已执行", StringComparison.Ordinal), result = firstClick, target_window = targetTitle, x, y, button });
        }

        if (type == "auto_click")
        {
            string title = task["window_title"]?.GetValue<string>() ?? "";
            if (string.IsNullOrWhiteSpace(title))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_TITLE_REQUIRED", message = "自动点击必须提供 window_title。" });

            string activation = GptLocal.Desktop.WindowsControl.ActivateWindow(title);
            if (!activation.StartsWith("已切换到窗口：", StringComparison.Ordinal))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_ACTIVATION_FAILED", message = activation });

            string targetTitle = activation["已切换到窗口：".Length..];
            await Task.Delay(250, cancellationToken);
            if (!GptLocal.Desktop.WindowsControl.IsForegroundWindow(targetTitle))
                return JsonSerializer.Serialize(new { ok = false, code = "TARGET_WINDOW_LOST", message = "自动点击目标窗口在启动前失去前台。" });
            int x = task["x"]?.GetValue<int>() ?? -1;
            int y = task["y"]?.GetValue<int>() ?? -1;
            int intervalMs = task["interval_ms"]?.GetValue<int>() ?? 1000;
            int count = task["count"]?.GetValue<int>() ?? 10;
            string mode = task["click_mode"]?.GetValue<string>() ?? "left";

            if (intervalMs is not (500 or 1000 or 5000 or 10000))
                return JsonSerializer.Serialize(new { ok = false, code = "INVALID_CLICK_INTERVAL", message = "点击间隔只允许 500、1000、5000 或 10000 毫秒。" });
            if (count is not (0 or 10 or 100))
                return JsonSerializer.Serialize(new { ok = false, code = "INVALID_CLICK_COUNT", message = "点击次数只允许 10、100 或 0（持续）。" });
            if (mode is not ("left" or "right" or "double"))
                return JsonSerializer.Serialize(new { ok = false, code = "INVALID_CLICK_MODE", message = "点击模式只允许 left、right 或 double。" });

            long completedCycles = 0;
            long totalClicks = 0;
            try
            {
                while (count == 0 || completedCycles < count)
                {
                    if (waitIfPaused is not null)
                        await waitIfPaused(cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();

                    if (!GptLocal.Desktop.WindowsControl.IsForegroundWindow(targetTitle))
                        return JsonSerializer.Serialize(new
                        {
                            ok = false, code = "TARGET_WINDOW_LOST",
                            message = "目标窗口不再位于前台，自动点击已安全停止。",
                            cycles_completed = completedCycles, total_clicks = totalClicks
                        });

                    string first = GptLocal.Desktop.WindowsControl.Click(x, y, mode == "right" ? "right" : "left");
                    if (!first.StartsWith("已执行", StringComparison.Ordinal))
                        return JsonSerializer.Serialize(new
                        {
                            ok = false, code = "CLICK_FAILED", message = first,
                            cycles_completed = completedCycles, total_clicks = totalClicks
                        });
                    totalClicks++;

                    if (mode == "double")
                    {
                        await Task.Delay(120, cancellationToken);
                        if (!GptLocal.Desktop.WindowsControl.IsForegroundWindow(targetTitle))
                            return JsonSerializer.Serialize(new
                            {
                                ok = false, code = "TARGET_WINDOW_LOST",
                                message = "双击过程中目标窗口失去前台，已停止后续点击。",
                                cycles_completed = completedCycles, total_clicks = totalClicks
                            });
                        string second = GptLocal.Desktop.WindowsControl.Click(x, y, "left");
                        if (!second.StartsWith("已执行", StringComparison.Ordinal))
                            return JsonSerializer.Serialize(new
                            {
                                ok = false, code = "CLICK_FAILED", message = second,
                                cycles_completed = completedCycles, total_clicks = totalClicks
                            });
                        totalClicks++;
                    }

                    completedCycles++;
                    if (count > 0 && completedCycles >= count) break;
                    await Task.Delay(intervalMs, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                return JsonSerializer.Serialize(new
                {
                    ok = false, code = "CANCELLED", message = "自动点击已被急停取消。",
                    cycles_completed = completedCycles, total_clicks = totalClicks
                });
            }

            return JsonSerializer.Serialize(new
            {
                ok = true, cycles_completed = completedCycles, total_clicks = totalClicks,
                click_mode = mode, interval_ms = intervalMs, count,
                message = count == 0 ? "持续点击已停止。" : "自动点击已完成。"
            });
        }

        if (type == "move_mouse")
        {
            string title = task["window_title"]?.GetValue<string>() ?? "";
            if (string.IsNullOrWhiteSpace(title))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_TITLE_REQUIRED", message = "鼠标移动必须提供 window_title。" });
            string activation = GptLocal.Desktop.WindowsControl.ActivateWindow(title);
            if (!activation.StartsWith("已切换到窗口：", StringComparison.Ordinal))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_ACTIVATION_FAILED", message = activation });
            string targetTitle = activation["已切换到窗口：".Length..];
            await Task.Delay(250, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!GptLocal.Desktop.WindowsControl.IsForegroundWindow(targetTitle))
                return JsonSerializer.Serialize(new { ok = false, code = "TARGET_WINDOW_LOST", message = "目标窗口在操作前失去前台。" });
            int x = task["x"]?.GetValue<int>() ?? -1;
            int y = task["y"]?.GetValue<int>() ?? -1;
            string result = GptLocal.Desktop.DesktopAutomationTools.MoveMouse(x, y);
            return JsonSerializer.Serialize(new { ok = result.StartsWith("鼠标已移动到", StringComparison.Ordinal), result, x, y });
        }

        if (type == "scroll")
        {
            string title = task["window_title"]?.GetValue<string>() ?? "";
            if (string.IsNullOrWhiteSpace(title))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_TITLE_REQUIRED", message = "滚动操作必须提供 window_title。" });
            string activation = GptLocal.Desktop.WindowsControl.ActivateWindow(title);
            if (!activation.StartsWith("已切换到窗口：", StringComparison.Ordinal))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_ACTIVATION_FAILED", message = activation });
            string targetTitle = activation["已切换到窗口：".Length..];
            await Task.Delay(250, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!GptLocal.Desktop.WindowsControl.IsForegroundWindow(targetTitle))
                return JsonSerializer.Serialize(new { ok = false, code = "TARGET_WINDOW_LOST", message = "目标窗口在操作前失去前台。" });
            int x = task["x"]?.GetValue<int>() ?? -1;
            int y = task["y"]?.GetValue<int>() ?? -1;
            int delta = task["delta"]?.GetValue<int>() ?? 0;
            string result = GptLocal.Desktop.DesktopAutomationTools.Scroll(x, y, delta);
            return JsonSerializer.Serialize(new { ok = result.StartsWith("已在", StringComparison.Ordinal), result, x, y, delta });
        }

        if (type == "drag")
        {
            string title = task["window_title"]?.GetValue<string>() ?? "";
            if (string.IsNullOrWhiteSpace(title))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_TITLE_REQUIRED", message = "拖动操作必须提供 window_title。" });
            string activation = GptLocal.Desktop.WindowsControl.ActivateWindow(title);
            if (!activation.StartsWith("已切换到窗口：", StringComparison.Ordinal))
                return JsonSerializer.Serialize(new { ok = false, code = "WINDOW_ACTIVATION_FAILED", message = activation });
            string targetTitle = activation["已切换到窗口：".Length..];
            await Task.Delay(250, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!GptLocal.Desktop.WindowsControl.IsForegroundWindow(targetTitle))
                return JsonSerializer.Serialize(new { ok = false, code = "TARGET_WINDOW_LOST", message = "目标窗口在操作前失去前台。" });
            int fromX = task["from_x"]?.GetValue<int>() ?? -1;
            int fromY = task["from_y"]?.GetValue<int>() ?? -1;
            int toX = task["to_x"]?.GetValue<int>() ?? -1;
            int toY = task["to_y"]?.GetValue<int>() ?? -1;
            string button = task["button"]?.GetValue<string>() ?? "left";
            if (button is not ("left" or "right"))
                return JsonSerializer.Serialize(new { ok = false, code = "INVALID_MOUSE_BUTTON", message = "button 只允许 left 或 right。" });
            string result = await Task.Run(
                () => GptLocal.Desktop.DesktopAutomationTools.Drag(fromX, fromY, toX, toY, button, cancellationToken),
                CancellationToken.None);
            return JsonSerializer.Serialize(new { ok = result.StartsWith("已完成", StringComparison.Ordinal), result });
        }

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
            // D 盘授权工作区内的写入自动执行；覆盖必须显式 overwrite=true，且下方始终先备份。
            cancellationToken.ThrowIfCancellationRequested();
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

            cancellationToken.ThrowIfCancellationRequested();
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

            string expectedHash = Convert.ToHexString(SHA256.HashData(bytes));
            byte[] writtenBytes = await File.ReadAllBytesAsync(file, cancellationToken);
            string actualHash = Convert.ToHexString(SHA256.HashData(writtenBytes));
            bool verified = writtenBytes.Length == bytes.Length &&
                string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase);

            return JsonSerializer.Serialize(new
            {
                ok = verified,
                code = verified ? null : "WRITE_VERIFY_FAILED",
                path = relativePath,
                bytes_written = bytes.Length,
                bytes_verified = writtenBytes.Length,
                sha256 = actualHash,
                expected_sha256 = expectedHash,
                verified,
                backup_created = backupCreated,
                message = verified ? "文件写入后重新读取校验通过。" : "文件已写入，但重新读取后的长度或 SHA-256 不匹配。"
            });
        }

        return JsonSerializer.Serialize(new { ok = false, code = "UNSUPPORTED_TASK", message = "不支持的任务类型：" + type });
    }
}