using System.Text.Json.Nodes;
using System.Drawing.Drawing2D;

namespace GptLocal.Desktop;

public sealed class MainForm : Form
{
    private readonly ComboBox _provider = new() { Width = 140, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly TextBox _endpoint = new() { Width = 250, Text = "http://localhost:11434" };
    private readonly TextBox _model = new() { Width = 180, Text = "qwen3.8:27b" };
    private readonly TextBox _apiKey = new() { Width = 260, UseSystemPasswordChar = true, PlaceholderText = "OpenAI API Key（安全保存）" };
    private readonly RichTextBox _chat = new() { Dock = DockStyle.Fill, ReadOnly = true, BackColor = Color.FromArgb(25, 28, 34), ForeColor = Color.Gainsboro, Font = new Font("Microsoft YaHei UI", 10), BorderStyle = BorderStyle.None };
    private readonly TextBox _prompt = new() { Dock = DockStyle.Fill, Multiline = true, Height = 82, Font = new Font("Microsoft YaHei UI", 10), PlaceholderText = "直接用中文告诉助手要做什么……（Enter 发送，Shift+Enter 换行）" };
    private readonly Button _send = new() { Text = "发送", Width = 100, Height = 44 };
    private readonly Button _saveKey = new() { Text = "保存 API Key", Width = 110 };
    private readonly Button _newChat = new() { Text = "新建对话", Width = 100 };
    private readonly Button _stop = new() { Text = "停止", Width = 80 };
    private readonly Label _status = new() { AutoSize = true, ForeColor = Color.LightGreen, Padding = new Padding(8, 7, 0, 0), Text = "Ollama 本地模式" };
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private readonly List<JsonObject> _ollamaHistory = new();
    private string? _previousResponseId;
    private CancellationTokenSource? _requestCts;

    private bool IsOllama => _provider.SelectedIndex == 0;

    public MainForm()
    {
        Text = "GPT 联网电脑助手";
        MinimumSize = new Size(900, 650);
        Size = new Size(1180, 820);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(34, 38, 46);
        ForeColor = Color.White;
        Icon = CreateRoundedIcon(System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application, 7);

        try { _apiKey.Text = CredentialStore.Read("GPTLocalDesktop/OpenAI") ?? ""; } catch { }

        _provider.Items.AddRange(new object[] { "Ollama 本地", "OpenAI 在线" });
        _provider.SelectedIndex = 0;

        var top = new Panel { Dock = DockStyle.Top, Height = 98, BackColor = Color.FromArgb(45, 50, 60) };
        var row1 = new FlowLayoutPanel { Location = new Point(12, 10), Size = new Size(1120, 36), WrapContents = false };
        row1.Controls.Add(new Label { Text = "AI 模式", AutoSize = true, Padding = new Padding(0, 8, 0, 0) });
        row1.Controls.Add(_provider);
        row1.Controls.Add(new Label { Text = "Ollama 地址", AutoSize = true, Padding = new Padding(10, 8, 0, 0), Name = "endpointLabel" });
        row1.Controls.Add(_endpoint);
        row1.Controls.Add(new Label { Text = "模型", AutoSize = true, Padding = new Padding(10, 8, 0, 0) });
        row1.Controls.Add(_model);

        var row2 = new FlowLayoutPanel { Location = new Point(12, 54), Size = new Size(1120, 36), WrapContents = false };
        row2.Controls.Add(_apiKey);
        row2.Controls.Add(_saveKey);
        row2.Controls.Add(_newChat);
        row2.Controls.Add(_stop);
        row2.Controls.Add(_status);
        top.Controls.Add(row1);
        top.Controls.Add(row2);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 116, Padding = new Padding(12), BackColor = Color.FromArgb(45, 50, 60) };
        var sendPanel = new Panel { Dock = DockStyle.Right, Width = 116, Padding = new Padding(8) };
        _send.Dock = DockStyle.Fill;
        sendPanel.Controls.Add(_send);
        bottom.Controls.Add(sendPanel);
        bottom.Controls.Add(_prompt);

        Controls.Add(_chat);
        Controls.Add(bottom);
        Controls.Add(top);
        ApplyRounded(this, 18);

        _provider.SelectedIndexChanged += (_, _) => UpdateProviderUi();
        UpdateProviderUi();
        _saveKey.Click += (_, _) => SaveApiKey();
        _newChat.Click += (_, _) =>
        {
            _previousResponseId = null;
            _ollamaHistory.Clear();
            AddLine("系统", "已新建对话，上下文已重置。");
        };
        _stop.Click += (_, _) => _requestCts?.Cancel();
        _send.Click += async (_, _) => await SendAsync();
        _prompt.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift) { e.SuppressKeyPress = true; await SendAsync(); }
        };

        AddLine("系统", "助手已启动。默认使用 Ollama 本地模式，不需要 OpenAI API 额度。选择“OpenAI 在线”可切换在线模式。两种模式共用屏幕截图、Windows 控制和联网搜索工具；工具调用能力取决于所选本地模型。");
    }

    private void UpdateProviderUi()
    {
        bool local = IsOllama;
        _endpoint.Visible = local;
        _apiKey.Visible = !local;
        _saveKey.Visible = !local;
        foreach (Control c in _endpoint.Parent!.Controls)
            if (c is Label l && l.Name == "endpointLabel") l.Visible = local;

        if (local && string.IsNullOrWhiteSpace(_model.Text) || local && _model.Text == "gpt-6.2-sol")
            _model.Text = "qwen3.8:27b";
        if (!local && (_model.Text == "qwen3.8:27b" || string.IsNullOrWhiteSpace(_model.Text)))
            _model.Text = "gpt-6.2-sol";
        _status.Text = local ? "Ollama 本地模式" : "OpenAI 在线模式";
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
        if (prompt.Length == 0 || !_send.Enabled) return;

        string apiKey = "";
        if (!IsOllama)
        {
            try { apiKey = GetApiKey(); }
            catch (Exception ex) { AddLine("错误", ex.Message); return; }
            if (string.IsNullOrWhiteSpace(apiKey))
            {
                MessageBox.Show(this, "请先填写 OpenAI API Key 并点击“保存 API Key”。", "尚未配置在线模型", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
        }

        _prompt.Clear();
        AddLine("你", prompt);
        _send.Enabled = false;
        _requestCts = new CancellationTokenSource();
        _status.Text = IsOllama ? "正在连接本地 Ollama…" : "正在连接 OpenAI…";
        try
        {
            if (IsOllama)
            {
                var client = new OllamaApiClient(_http, _endpoint.Text.Trim(), _model.Text.Trim());
                var answer = await client.RunTurnAsync(prompt, _ollamaHistory, ExecuteToolAsync,
                    text => BeginInvoke(new Action(() => AddLine("电脑", text))), _requestCts.Token);
                AddLine("GPT", answer);
                _status.Text = "本地模型已连接";
            }
            else
            {
                var client = new ResponsesApiClient(_http, apiKey, _model.Text.Trim());
                var result = await client.RunTurnAsync(prompt, _previousResponseId, ExecuteToolAsync,
                    text => BeginInvoke(new Action(() => AddLine("电脑", text))), _requestCts.Token);
                _previousResponseId = result.ResponseId;
                AddLine("GPT", result.Answer);
                _status.Text = "在线模型已连接";
            }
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
            case "web_search":
                return JsonValue.Create(await WebSearchService.SearchAsync(_http, S("query"), cancellationToken))!;
            case "capture_screen":
            {
                var shot = WindowsControl.CaptureScreenBytes();
                return new JsonObject
                {
                    ["text"] = "当前 Windows 桌面截图。请根据图像判断实际屏幕内容。",
                    ["image_base64"] = Convert.ToBase64String(shot)
                };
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
            case "desktop_info": return JsonValue.Create(DesktopAutomationTools.DesktopInfo())!;
            case "move_mouse": return JsonValue.Create(DesktopAutomationTools.MoveMouse(I("x"), I("y")))!;
            case "scroll_mouse": return JsonValue.Create(DesktopAutomationTools.Scroll(I("x"), I("y"), I("delta")))!;
            case "drag_mouse": return JsonValue.Create(DesktopAutomationTools.Drag(I("from_x"), I("from_y"), I("to_x"), I("to_y"), S("button")))!;
            case "press_key_combo": return JsonValue.Create(DesktopAutomationTools.PressKeyCombo(S("combo")))!;
            case "list_directory": return JsonValue.Create(DesktopAutomationTools.ListDirectory(S("path"), args["recursive"]?.GetValue<bool>() ?? false))!;
            case "read_text_file": return JsonValue.Create(DesktopAutomationTools.ReadTextFile(S("path")))!;
            case "create_directory":
            {
                var path = S("path");
                if (!Confirm($"允许创建目录吗？{Environment.NewLine}{path}")) return JsonValue.Create("用户拒绝了操作。")!;
                return JsonValue.Create(DesktopAutomationTools.CreateDirectory(path))!;
            }
            case "write_text_file":
            {
                var path = S("path"); var overwrite = args["overwrite"]?.GetValue<bool>() ?? false;
                if (!Confirm($"允许写入文件吗？{Environment.NewLine}{path}{(overwrite ? Environment.NewLine + "如文件存在，将先创建 .bak 备份。" : "")}")) return JsonValue.Create("用户拒绝了操作。")!;
                return JsonValue.Create(DesktopAutomationTools.WriteTextFile(path, S("content"), overwrite))!;
            }
            case "copy_file":
            {
                var source = S("source"); var destination = S("destination"); var overwrite = args["overwrite"]?.GetValue<bool>() ?? false;
                if (!Confirm($"允许复制文件吗？{Environment.NewLine}{source}{Environment.NewLine}→ {destination}")) return JsonValue.Create("用户拒绝了操作。")!;
                return JsonValue.Create(DesktopAutomationTools.CopyFile(source, destination, overwrite))!;
            }
            case "move_file":
            {
                var source = S("source"); var destination = S("destination"); var overwrite = args["overwrite"]?.GetValue<bool>() ?? false;
                if (!Confirm($"允许移动/重命名文件吗？{Environment.NewLine}{source}{Environment.NewLine}→ {destination}")) return JsonValue.Create("用户拒绝了操作。")!;
                return JsonValue.Create(DesktopAutomationTools.MoveFile(source, destination, overwrite))!;
            }
            default: return JsonValue.Create("未知工具：" + name)!;
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    // Apply the same transparent rounded mask to the shared GPT application icon.
    private static System.Drawing.Icon CreateRoundedIcon(System.Drawing.Icon source, int radius)
    {
        const int size = 64;
        using var sourceBitmap = source.ToBitmap();
        using var bitmap = new Bitmap(size, size);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = new GraphicsPath();
            int diameter = radius * 2;
            path.AddArc(0, 0, diameter, diameter, 180, 90);
            path.AddArc(size - diameter, 0, diameter, diameter, 270, 90);
            path.AddArc(size - diameter, size - diameter, diameter, diameter, 0, 90);
            path.AddArc(0, size - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            graphics.SetClip(path);
            graphics.DrawImage(sourceBitmap, new Rectangle(0, 0, size, size));
        }

        IntPtr handle = bitmap.GetHicon();
        try
        {
            using var icon = System.Drawing.Icon.FromHandle(handle);
            return (System.Drawing.Icon)icon.Clone();
        }
        finally { _ = DestroyIcon(handle); }
    }

    // Match the 18px outer-window radius used by the Agent desktop while
    // keeping the standard WinForms caption, system menu, and resize behavior.
    // Use the Win32 non-client hit-test contract so Windows performs native resizing.
    // This only supplies resize hit targets; it does not replace form controls or layout.
    private const int WmNcHitTest = 0x0084;
    private const int HtLeft = 10, HtRight = 11, HtTop = 12;
    private const int HtTopLeft = 13, HtTopRight = 14, HtBottom = 15;
    private const int HtBottomLeft = 16, HtBottomRight = 17;

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmNcHitTest && WindowState == FormWindowState.Normal &&
            FormBorderStyle == FormBorderStyle.Sizable)
        {
            Point p = PointToClient(Cursor.Position);
            int grip = Math.Max(6, (int)Math.Round(8 * DeviceDpi / 96.0));
            bool left = p.X >= 0 && p.X < grip;
            bool right = p.X <= ClientSize.Width && p.X > ClientSize.Width - grip;
            bool top = p.Y >= 0 && p.Y < grip;
            bool bottom = p.Y <= ClientSize.Height && p.Y > ClientSize.Height - grip;

            int hit = top && left ? HtTopLeft : top && right ? HtTopRight :
                      bottom && left ? HtBottomLeft : bottom && right ? HtBottomRight :
                      left ? HtLeft : right ? HtRight : top ? HtTop : bottom ? HtBottom : 0;

            if (hit != 0)
            {
                m.Result = (IntPtr)hit;
                return;
            }
        }

        base.WndProc(ref m);
    }

    private static void ApplyRounded(Form form, int radius)
    {
        void UpdateRegion()
        {
            if (form.Width < 2 || form.Height < 2) return;
            int diameter = Math.Min(radius * 2, Math.Min(form.Width, form.Height));
            using var path = new GraphicsPath();
            path.AddArc(0, 0, diameter, diameter, 180, 90);
            path.AddArc(form.Width - diameter, 0, diameter, diameter, 270, 90);
            path.AddArc(form.Width - diameter, form.Height - diameter, diameter, diameter, 0, 90);
            path.AddArc(0, form.Height - diameter, diameter, diameter, 90, 90);
            path.CloseFigure();
            var next = new Region(path);
            var previous = form.Region;
            form.Region = next;
            previous?.Dispose();
        }

        form.Resize += (_, _) => UpdateRegion();
        UpdateRegion();
    }

    private bool Confirm(string message) =>
        MessageBox.Show(this, message, "电脑操作确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes;
}
