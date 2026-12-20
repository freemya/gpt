using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace GptLocal.Desktop;

public sealed class MainForm : Form
{
    private readonly TextBox _endpoint = new() { Text = "http://localhost:11434", Width = 230 };
    private readonly TextBox _model = new() { Text = "qwen3.8:27b", Width = 180 };
    private readonly RichTextBox _chat = new() { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.FromArgb(25, 28, 34), ForeColor = Color.Gainsboro, Font = new Font("Microsoft YaHei UI", 10) };
    private readonly TextBox _prompt = new() { Dock = DockStyle.Fill, Multiline = true, Height = 76, Font = new Font("Microsoft YaHei UI", 10) };
    private readonly Button _send = new() { Text = "发送", Width = 100, Height = 42 };
    private readonly Button _screen = new() { Text = "截取屏幕", Width = 110 };
    private readonly Button _process = new() { Text = "查看进程", Width = 110 };
    private readonly Button _stop = new() { Text = "停止请求", Width = 110 };
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly List<JsonObject> _messages = [];
    private CancellationTokenSource? _requestCts;

    private const string ToolSchema = """
    [
      {"type":"function","function":{"name":"list_windows","description":"列出当前桌面可见窗口及标题、进程号。","parameters":{"type":"object","properties":{},"required":[]}}},
      {"type":"function","function":{"name":"capture_screen","description":"截取整个虚拟桌面并保存 PNG，返回文件路径。","parameters":{"type":"object","properties":{},"required":[]}}},
      {"type":"function","function":{"name":"list_processes","description":"列出当前 Windows 进程名称和 PID。","parameters":{"type":"object","properties":{},"required":[]}}},
      {"type":"function","function":{"name":"activate_window","description":"将标题包含指定文字的窗口切换到前台。","parameters":{"type":"object","properties":{"title_contains":{"type":"string"}},"required":["title_contains"]}}},
      {"type":"function","function":{"name":"launch_app","description":"启动一个本机程序，参数为 exe 路径或 Windows 可启动程序名。","parameters":{"type":"object","properties":{"file_name":{"type":"string"}},"required":["file_name"]}}},
      {"type":"function","function":{"name":"click","description":"在屏幕绝对坐标执行鼠标左键或右键点击。","parameters":{"type":"object","properties":{"x":{"type":"integer"},"y":{"type":"integer"},"button":{"type":"string","enum":["left","right"]}},"required":["x","y","button"]}}},
      {"type":"function","function":{"name":"type_text","description":"向当前前台窗口输入普通文本。","parameters":{"type":"object","properties":{"text":{"type":"string"}},"required":["text"]}}},
      {"type":"function","function":{"name":"press_key","description":"按下一个支持的键：Enter、Tab、Esc、Space、方向键、Ctrl、Alt、Shift、F1-F12。","parameters":{"type":"object","properties":{"key":{"type":"string"}},"required":["key"]}}}
    ]
    """;

    public MainForm()
    {
        Text = "GPT 本地电脑助手 - 便携版";
        MinimumSize = new Size(900, 650);
        Size = new Size(1120, 780);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(34, 38, 46);
        ForeColor = Color.White;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 48, Padding = new Padding(10, 8, 8, 4), BackColor = Color.FromArgb(45, 50, 60), WrapContents = false };
        top.Controls.Add(new Label { Text = "模型服务", AutoSize = true, Padding = new Padding(0, 7, 0, 0) });
        top.Controls.Add(_endpoint);
        top.Controls.Add(new Label { Text = "模型", AutoSize = true, Padding = new Padding(8, 7, 0, 0) });
        top.Controls.Add(_model);
        top.Controls.Add(_screen);
        top.Controls.Add(_process);
        top.Controls.Add(_stop);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 112, Padding = new Padding(10), BackColor = Color.FromArgb(45, 50, 60) };
        var sendPanel = new Panel { Dock = DockStyle.Right, Width = 112, Padding = new Padding(8) };
        _send.Dock = DockStyle.Fill;
        sendPanel.Controls.Add(_send);
        bottom.Controls.Add(sendPanel);
        bottom.Controls.Add(_prompt);

        Controls.Add(_chat);
        Controls.Add(bottom);
        Controls.Add(top);

        _send.Click += async (_, _) => await SendAsync();
        _prompt.KeyDown += async (_, e) => { if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; await SendAsync(); } };
        _screen.Click += (_, _) => CaptureScreen();
        _process.Click += (_, _) => ShowProcesses();
        _stop.Click += (_, _) => _requestCts?.Cancel();
        AddLine("系统", "便携版已启动。模型通过本机 Ollama 接入，不需要 API Key。模型支持工具调用时，GPT 可以查看窗口、截图，并在你逐项确认后操作鼠标、键盘和启动程序。请先确认 Ollama 正在运行，模型名称与本机一致。");
    }

    private void AddLine(string who, string text)
    {
        _chat.SelectionStart = _chat.TextLength;
        _chat.SelectionColor = who == "你" ? Color.LightSkyBlue : who == "GPT" ? Color.LightGreen : Color.Khaki;
        _chat.AppendText($"[{who}] {text}\r\n\r\n");
        _chat.ScrollToCaret();
    }

    private async Task SendAsync()
    {
        var prompt = _prompt.Text.Trim();
        if (prompt.Length == 0) return;
        _prompt.Clear();
        AddLine("你", prompt);
        if (_messages.Count == 0)
            _messages.Add(new JsonObject { ["role"] = "system", ["content"] = "你是 Windows 本地电脑助手。需要查看电脑状态时调用 list_windows、capture_screen、list_processes。需要操作电脑时必须调用工具，不要假装已执行。每次只执行必要动作；工具会要求用户确认。截图返回文件路径，你不能直接读取图片内容，因此不要声称看到了截图像素。危险操作不得尝试。" });
        _messages.Add(new JsonObject { ["role"] = "user", ["content"] = prompt });
        _send.Enabled = false;
        _requestCts = new CancellationTokenSource();
        try
        {
            var url = _endpoint.Text.Trim().TrimEnd('/') + "/api/chat";
            for (var turn = 0; turn < 8; turn++)
            {
                var body = new JsonObject
                {
                    ["model"] = _model.Text.Trim(),
                    ["stream"] = false,
                    ["messages"] = new JsonArray(_messages.Select(x => (JsonNode?)x.DeepClone()).ToArray()),
                    ["tools"] = JsonNode.Parse(ToolSchema)
                };
                using var response = await _http.PostAsJsonAsync(url, body, _requestCts.Token);
                var raw = await response.Content.ReadAsStringAsync(_requestCts.Token);
                if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Ollama 返回 {(int)response.StatusCode}: {raw}");
                var result = JsonNode.Parse(raw);
                var message = result?["message"] as JsonObject ?? throw new InvalidOperationException("Ollama 响应中没有 message。");
                var calls = message["tool_calls"] as JsonArray;
                if (calls is null || calls.Count == 0)
                {
                    var answer = message["content"]?.GetValue<string>() ?? "(模型没有返回文本)";
                    _messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = answer });
                    AddLine("GPT", answer);
                    return;
                }

                _messages.Add((JsonObject)message.DeepClone());
                foreach (var call in calls)
                {
                    var function = call?["function"];
                    var name = function?["name"]?.GetValue<string>() ?? "";
                    var args = function?["arguments"] as JsonObject ?? new JsonObject();
                    var output = await ExecuteToolAsync(name, args);
                    _messages.Add(new JsonObject
                    {
                        ["role"] = "tool",
                        ["tool_name"] = name,
                        ["content"] = output
                    });
                    AddLine("电脑工具", $"{name}: {output}");
                }
            }
            AddLine("系统", "已达到单次对话工具调用上限（8 轮），为避免无限操作已停止。");
        }
        catch (OperationCanceledException) { AddLine("系统", "请求已停止。"); }
        catch (Exception ex) { AddLine("错误", ex.Message); }
        finally { _send.Enabled = true; _requestCts?.Dispose(); _requestCts = null; }
    }

    private Task<string> ExecuteToolAsync(string name, JsonObject args)
    {
        string GetString(string key) => args[key]?.GetValue<string>() ?? "";
        int GetInt(string key) => args[key]?.GetValue<int>() ?? 0;
        try
        {
            switch (name)
            {
                case "list_windows": return Task.FromResult(WindowsControl.ListWindows());
                case "capture_screen": return Task.FromResult(WindowsControl.CaptureScreen());
                case "list_processes": return Task.FromResult(WindowsControl.ListProcesses());
                case "activate_window":
                {
                    var title = GetString("title_contains");
                    if (!ConfirmAction($"允许切换到窗口标题包含“{title}”的窗口吗？")) return Task.FromResult("用户拒绝了操作。");
                    return Task.FromResult(WindowsControl.ActivateWindow(title));
                }
                case "launch_app":
                {
                    var file = GetString("file_name");
                    if (!ConfirmAction($"允许启动程序吗？\r\n\r\n{file}")) return Task.FromResult("用户拒绝了操作。");
                    return Task.FromResult(WindowsControl.LaunchApp(file));
                }
                case "click":
                {
                    var x = GetInt("x"); var y = GetInt("y"); var button = GetString("button");
                    if (!ConfirmAction($"允许执行鼠标{(button == "right" ? "右键" : "左键")}点击？\r\n坐标：{x}, {y}")) return Task.FromResult("用户拒绝了操作。");
                    return Task.FromResult(WindowsControl.Click(x, y, button));
                }
                case "type_text":
                {
                    var text = GetString("text");
                    if (!ConfirmAction($"允许向当前前台窗口输入以下内容吗？\r\n\r\n{text}")) return Task.FromResult("用户拒绝了操作。");
                    return Task.FromResult(WindowsControl.TypeText(text));
                }
                case "press_key":
                {
                    var key = GetString("key");
                    if (!ConfirmAction($"允许按下 {key} 键吗？")) return Task.FromResult("用户拒绝了操作。");
                    return Task.FromResult(WindowsControl.PressKey(key));
                }
                default: return Task.FromResult($"未知工具：{name}");
            }
        }
        catch (Exception ex) { return Task.FromResult($"工具执行失败：{ex.Message}"); }
    }

    private bool ConfirmAction(string message) =>
        MessageBox.Show(this, message, "电脑操作确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;

    private void CaptureScreen()
    {
        try { AddLine("系统", WindowsControl.CaptureScreen()); }
        catch (Exception ex) { AddLine("错误", ex.Message); }
    }

    private void ShowProcesses()
    {
        var text = WindowsControl.ListProcesses();
        var dlg = new Form { Text = "当前进程", Size = new Size(650, 600), StartPosition = FormStartPosition.CenterParent };
        dlg.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, WordWrap = false, Text = text });
        dlg.ShowDialog(this);
    }
}
