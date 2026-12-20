using System.Diagnostics;
using System.Drawing.Imaging;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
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
        AddLine("系统", "便携版已启动。本版本通过本地 Ollama 接入模型，不需要 API Key。先确认 Ollama 正在运行，模型名称与本机一致。\n电脑操作工具目前采用逐项确认，避免模型未经允许执行危险操作。");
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
        _messages.Add(new JsonObject { ["role"] = "user", ["content"] = prompt });
        _send.Enabled = false;
        _requestCts = new CancellationTokenSource();
        try
        {
            var url = _endpoint.Text.Trim().TrimEnd('/') + "/api/chat";
            var body = new JsonObject
            {
                ["model"] = _model.Text.Trim(),
                ["stream"] = false,
                ["messages"] = new JsonArray(_messages.Select(x => (JsonNode?)x.DeepClone()).ToArray())
            };
            using var response = await _http.PostAsJsonAsync(url, body, _requestCts.Token);
            var raw = await response.Content.ReadAsStringAsync(_requestCts.Token);
            if (!response.IsSuccessStatusCode) throw new InvalidOperationException($"Ollama 返回 {(int)response.StatusCode}: {raw}");
            var result = JsonNode.Parse(raw);
            var answer = result?["message"]?["content"]?.GetValue<string>() ?? "(模型没有返回文本)";
            _messages.Add(new JsonObject { ["role"] = "assistant", ["content"] = answer });
            AddLine("GPT", answer);
        }
        catch (OperationCanceledException) { AddLine("系统", "请求已停止。"); }
        catch (Exception ex) { AddLine("错误", ex.Message); }
        finally { _send.Enabled = true; _requestCts?.Dispose(); _requestCts = null; }
    }

    private void CaptureScreen()
    {
        try
        {
            var dir = Path.Combine(AppContext.BaseDirectory, "Screenshots");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"screen_{DateTime.Now:yyyyMMdd_HHmmss}.png");
            using var bmp = new Bitmap(Screen.PrimaryScreen!.Bounds.Width, Screen.PrimaryScreen.Bounds.Height);
            using (var g = Graphics.FromImage(bmp)) g.CopyFromScreen(Screen.PrimaryScreen.Bounds.Location, Point.Empty, bmp.Size);
            bmp.Save(path, ImageFormat.Png);
            AddLine("系统", $"屏幕截图已保存：{path}");
        }
        catch (Exception ex) { AddLine("错误", ex.Message); }
    }

    private void ShowProcesses()
    {
        var rows = Process.GetProcesses().OrderBy(p => SafeName(p)).Select(p => $"{p.Id,7}  {SafeName(p)}");
        var text = string.Join(Environment.NewLine, rows);
        var dlg = new Form { Text = "当前进程", Size = new Size(650, 600), StartPosition = FormStartPosition.CenterParent };
        dlg.Controls.Add(new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, Dock = DockStyle.Fill, WordWrap = false, Text = text });
        dlg.ShowDialog(this);
    }

    private static string SafeName(Process p) { try { return p.ProcessName; } catch { return "(不可读取)"; } }
}
