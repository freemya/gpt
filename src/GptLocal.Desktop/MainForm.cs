using System.Text.Json.Nodes;

namespace GptLocal.Desktop;

public sealed class MainForm : Form
{
    private readonly TextBox _apiKey = new() { Width = 300, UseSystemPasswordChar = true, PlaceholderText = "粘贴 OpenAI API Key（保存在 Windows 凭据管理器）" };
    private readonly TextBox _model = new() { Width = 170, Text = "gpt-6.2-sol" };
    private readonly RichTextBox _chat = new() { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.FromArgb(25, 28, 34), ForeColor = Color.Gainsboro, Font = new Font("Microsoft YaHei UI", 10), BorderStyle = BorderStyle.None };
    private readonly TextBox _prompt = new() { Dock = DockStyle.Fill, Multiline = true, Height = 82, Font = new Font("Microsoft YaHei UI", 10), PlaceholderText = "直接用中文告诉助手要做什么……（Enter 发送，Shift+Enter 换行）" };
    private readonly Button _send = new() { Text = "发送", Width = 100, Height = 44 };
    private readonly Button _saveKey = new() { Text = "保存 API Key", Width = 110 };
    private readonly Button _newChat = new() { Text = "新建对话", Width = 100 };
    private readonly Button _stop = new() { Text = "停止", Width = 80 };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Color.LightGreen, Padding = new Padding(8, 7, 0, 0), Text = "在线模式" };
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(3) };
    private string? _previousResponseId;
    private CancellationTokenSource? _requestCts;

    public MainForm()
    {
        Text = "GPT 联网电脑助手";
        MinimumSize = new Size(900, 650);
        Size = new Size(1180, 820);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(34, 38, 46);
        ForeColor = Color.White;

        try { _apiKey.Text = CredentialStore.Read("GPTLocalDesktop/OpenAI") ?? ""; } catch { }

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 58, Padding = new Padding(12, 10, 8, 4), BackColor = Color.FromArgb(45, 50, 60), WrapContents = false };
        top.Controls.Add(new Label { Text = "在线模型", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
        top.Controls.Add(_model);
        top.Controls.Add(_apiKey);
        top.Controls.Add(_saveKey);
        top.Controls.Add(_newChat);
        top.Controls.Add(_stop);
        top.Controls.Add(_status);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 116, Padding = new Padding(12), BackColor = Color.FromArgb(45, 50, 60) };
        var sendPanel = new Panel { Dock = DockStyle.Right, Width = 116, Padding = new Padding(8) };
        _send.Dock = DockStyle.Fill;
        sendPanel.Controls.Add(_send);
        bottom.Controls.Add(sendPanel);
        bottom.Controls.Add(_prompt);

        Controls.Add(_chat);
        Controls.Add(bottom);
        Controls.Add(top);

        _saveKey.Click += (_, _) => SaveApiKey();
        _newChat.Click += (_, _) => { _previousResponseId = null; AddLine("系统", "已新建对话，上下文已重置。"); };
        _stop.Click += (_, _) => _requestCts?.Cancel();
        _send.Click += async (_, _) => await SendAsync();
        _prompt.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; await SendAsync(); }
        };

        AddLine("系统", "联网电脑助手已启动。先保存 OpenAI API Key，然后直接输入中文指令。支持在线模型对话、网页搜索、屏幕截图视觉分析，以及本机窗口、鼠标和键盘操作。电脑操作会在执行前征求确认。");
    }

    private void SaveApiKey()
    {
        var key = _apiKey.Text.Trim();
        if (!key.StartsWith("sk-", StringComparison.Ordinal))
        {
            MessageBox.Show(this, "请填写有效格式的 OpenAI API Key。", "API Key", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        try
        {
            CredentialStore.Write("GPTLocalDesktop/OpenAI", key);
            _apiKey.Clear();
            _status.Text = "API Key 已安全保存";
            AddLine("系统", "API Key 已保存到 Windows 凭据管理器，不写入配置文件。");
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "保存失败", MessageBoxButtons.OK, MessageBoxIcon.Error); }
    }

    private string GetApiKey()
    {
        var typed = _apiKey.Text.Trim();
        if (typed.StartsWith("sk-", StringComparison.Ordinal)) return typed;
        return CredentialStore.Read("GPTLocalDesktop/OpenAI") ?? "";
    }

    private void AddLine(string who, string text)
    {
        _chat.SelectionStart = _chat.TextLength;
        _chat.SelectionColor = who switch { "你" => Color.LightSkyBlue, "GPT" => Color.LightGreen, "电脑" => Color.Khaki, _ => Color.Silver };
        _chat.AppendText($"[{who}] {text}{Environment.NewLine}{Environment.NewLine}");
        _chat.ScrollToCaret();
    }

    private async Task SendAsync()
    {
        var prompt = _prompt.Text.Trim();
        if (prompt.Length == 0) return;
        string apiKey;
        try { apiKey = GetApiKey(); }
        catch (Exception ex) { AddLine("错误", ex.Message); return; }
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            MessageBox.Show(this, "请先粘贴 OpenAI API Key 并点击“保存 API Key”。", "尚未配置在线模型", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        _prompt.Clear();
        AddLine("你", prompt);
        _send.Enabled = false;
        _requestCts = new CancellationTokenSource();
        _status.Text = "正在连接在线模型…";
        try
        {
            var client = new ResponsesApiClient(_http, apiKey, _model.Text.Trim());
            var result = await client.RunTurnAsync(prompt, _previousResponseId, ExecuteToolAsync,
                text => BeginInvoke(new Action(() => AddLine("电脑", text))), _requestCts.Token);
            _previousResponseId = result.ResponseId;
            AddLine("GPT", result.Answer);
            _status.Text = "已连接";
        }
        catch (OperationCanceledException) { AddLine("系统", "已停止当前请求。"); _status.Text = "已停止"; }
        catch (Exception ex) { AddLine("错误", ex.Message); _status.Text = "连接失败"; }
        finally { _send.Enabled = true; _requestCts?.Dispose(); _requestCts = null; }
    }

    private async Task<JsonNode> ExecuteToolAsync(string name, JsonObject args, CancellationToken cancellationToken)
    {
        string S(string key) => args[key]?.GetValue<string>() ?? "";
        int I(string key) => args[key]?.GetValue<int>() ?? 0;
        switch (name)
        {
            case "capture_screen":
            {
                var shot = WindowsControl.CaptureScreenBytes();
                var base64 = Convert.ToBase64String(shot);
                return new JsonArray(
                    new JsonObject { ["type"] = "input_text", ["text"] = "当前 Windows 桌面截图。请根据图像判断实际屏幕内容。" },
                    new JsonObject { ["type"] = "input_image", ["image_url"] = "data:image/png;base64," + base64, ["detail"] = "original" });
            }
            case "list_windows": return JsonValue.Create(WindowsControl.ListWindows())!;
            case "list_processes": return JsonValue.Create(WindowsControl.ListProcesses())!;
            case "activate_window":
            {
                var title = S("title_contains");
                if (!Confirm($"允许切换到窗口标题包含“{title}”的窗口吗？")) return JsonValue.Create("用户拒绝了操作。")!;
                return JsonValue.Create(WindowsControl.ActivateWindow(title))!;
            }
            case "launch_app":
            {
                var file = S("file_name");
                if (!Confirm($"允许启动这个程序吗？{Environment.NewLine}{file}")) return JsonValue.Create("用户拒绝了操作。")!;
                return JsonValue.Create(WindowsControl.LaunchApp(file))!;
            }
            case "click":
            {
                var x = I("x"); var y = I("y"); var button = S("button");
                if (!Confirm($"允许鼠标{(button == "right" ? "右键" : "左键")}点击坐标 ({x}, {y}) 吗？")) return JsonValue.Create("用户拒绝了操作。")!;
                return JsonValue.Create(WindowsControl.Click(x, y, button))!;
            }
            case "type_text":
            {
                var text = S("text");
                if (!Confirm($"允许向当前窗口输入以下内容吗？{Environment.NewLine}{Environment.NewLine}{text}")) return JsonValue.Create("用户拒绝了操作。")!;
                return JsonValue.Create(WindowsControl.TypeText(text))!;
            }
            case "press_key":
            {
                var key = S("key");
                if (!Confirm($"允许按下 {key} 键吗？")) return JsonValue.Create("用户拒绝了操作。")!;
                return JsonValue.Create(WindowsControl.PressKey(key))!;
            }
            case "search_files":
            {
                var folder = S("folder"); var pattern = S("pattern");
                return JsonValue.Create(WindowsControl.SearchFiles(folder, pattern))!;
            }
            default: return JsonValue.Create("未知工具：" + name)!;
        }
    }

    private bool Confirm(string message) =>
        MessageBox.Show(this, message, "电脑操作确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
}
