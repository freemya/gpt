using System.Diagnostics;
using System.Text.Json;

namespace GptLocal.AgentDesktop;

internal sealed partial class MainForm
{
    private readonly TextBox diagnosticCommandBox = new()
    {
        Dock = DockStyle.Fill, BorderStyle = BorderStyle.None,
        BackColor = Color.FromArgb(12, 15, 21), ForeColor = Color.White,
        Font = new Font("Consolas", 10), PlaceholderText = "输入命令，例如 doctor"
    };
    private readonly TextBox diagnosticOutputBox = MakeOutputBox();
    private readonly TextBox clipboardPreviewBox = MakeOutputBox();
    private readonly CheckBox allowClipboardRead = new()
    {
        Text = "允许本地助手读取剪贴板（默认关闭）", Checked = false,
        AutoSize = true, ForeColor = Color.Gainsboro, BackColor = PanelBg,
        Font = new Font("Segoe UI", 8)
    };
    private readonly Button runDiagnostic = MakeButton("执行诊断命令", true);
    private readonly Button readClipboard = MakeButton("读取并检查剪贴板");
    private string lastErrorDetail = "暂无记录";

    private TabPage BuildDiagnosticsPage()
    {
        var page = new TabPage("诊断 / 剪贴板") { BackColor = PanelBg, Padding = new Padding(8) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 10, BackColor = PanelBg };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 43));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 57));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 22));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        grid.Controls.Add(MakeLabel("内置诊断命令（白名单，不启动 CMD / PowerShell）", Color.White, 8, true), 0, 0);
        var commandPanel = new Panel { Dock = DockStyle.Fill, BackColor = Raised, Padding = new Padding(9, 6, 9, 4) };
        commandPanel.Controls.Add(diagnosticCommandBox);
        ApplyRounded(commandPanel, 10);
        grid.Controls.Add(commandPanel, 0, 1);
        runDiagnostic.Dock = DockStyle.Fill;
        grid.Controls.Add(runDiagnostic, 0, 2);
        diagnosticOutputBox.Font = new Font("Consolas", 8);
        grid.Controls.Add(diagnosticOutputBox, 0, 3);
        grid.Controls.Add(MakeLabel("剪贴板读取（必须手动开启并点击读取）", Color.White, 8, true), 0, 4);
        grid.Controls.Add(allowClipboardRead, 0, 5);
        readClipboard.Dock = DockStyle.Fill;
        grid.Controls.Add(readClipboard, 0, 6);
        clipboardPreviewBox.Font = new Font("Consolas", 8);
        grid.Controls.Add(clipboardPreviewBox, 0, 7);
        grid.Controls.Add(MakeLabel("剪贴板内容只预览和校验，不会自动执行或入队。", Muted, 8), 0, 8);
        grid.Controls.Add(MakeLabel("命令：help / status / doctor / webview / observer / dom / queue / last-error / logs / version", Muted, 7), 0, 9);
        page.Controls.Add(grid);
        ApplyRounded(diagnosticCommandBox, 8);
        ApplyRounded(diagnosticOutputBox, 10);
        ApplyRounded(clipboardPreviewBox, 10);
        runDiagnostic.Click += async (_, _) => await ExecuteDiagnosticCommandAsync();
        diagnosticCommandBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Shift)
            {
                e.SuppressKeyPress = true;
                await ExecuteDiagnosticCommandAsync();
            }
        };
        readClipboard.Click += (_, _) => ReadAndInspectClipboard();
        return page;
    }

    private async Task ExecuteDiagnosticCommandAsync()
    {
        string input = diagnosticCommandBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(input)) input = "help";
        string[] parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        string command = parts[0].ToLowerInvariant();
        var timer = Stopwatch.StartNew();
        int exitCode = 0;
        string stdout = "";
        string stderr = "";
        try
        {
            if (parts.Length > 1 && command != "help")
            {
                exitCode = 2;
                stderr = "该诊断命令不接受参数。";
            }
            else
            {
                switch (command)
                {
                    case "help":
                        stdout = "可用命令：\r\nhelp        显示帮助\r\nstatus      应用与任务状态\r\ndoctor      综合自检\r\nwebview     网页连接状态\r\nobserver    ChatGPT 监听器与 DOM 统计\r\nqueue       当前任务队列\r\nlast-error  最近一次错误\r\nlogs        最近日志\r\nversion     程序版本\r\ndom         页面消息节点结构（不读取消息正文）\r\n\r\n命令只读取本地状态，不执行系统命令。";
                        break;
                    case "status":
                        stdout = $"程序：运行中\r\n工作目录：{agent.Root}\r\nWebView2：{(web.CoreWebView2 is null ? "未初始化" : "已初始化")}\r\n自动运行：{(autoRunEnabled ? "开启" : "关闭")}\r\n队列暂停：{queuePaused}\r\n正在执行：{isExecuting}\r\n待执行任务：{(pending is null ? 0 : 1)}\r\n排队任务：{queuedTasks.Count}\r\n剪贴板读取授权：{allowClipboardRead.Checked}";
                        break;
                    case "doctor":
                        var checks = new List<(string Name, bool Ok, string Detail)>
                        {
                            ("D盘", Directory.Exists(@"D:\"), Directory.Exists(@"D:\") ? "可用" : "不可用（程序要求 D 盘）"),
                            ("工作目录", Directory.Exists(agent.Root), agent.Root),
                            ("数据目录", Directory.Exists(@"D:\GPTLocalAgentData"), @"D:\GPTLocalAgentData"),
                            ("日志目录", Directory.Exists(persistentLog.DirectoryPath), persistentLog.DirectoryPath),
                            ("WebView2", web.CoreWebView2 is not null, web.CoreWebView2 is null ? "尚未初始化" : "已初始化"),
                            ("任务执行器", true, "白名单任务执行器已加载")
                        };
                        stdout = string.Join("\r\n", checks.Select(x => $"{(x.Ok ? "[OK]" : "[FAIL]")} {x.Name}：{x.Detail}"));
                        if (checks.Any(x => !x.Ok)) { exitCode = 6; stderr = "至少一个组件未就绪或路径不可用。"; }
                        break;
                    case "webview":
                        stdout = $"初始化：{(web.CoreWebView2 is null ? "否" : "是")}\r\n地址：{web.Source?.ToString() ?? "无"}\r\n状态：{status.Text}";
                        if (web.CoreWebView2 is null) { exitCode = 6; stderr = "WebView2 尚未初始化。"; }
                        break;
                    case "observer":
                        if (web.CoreWebView2 is null) { exitCode = 6; stderr = "WebView2 尚未初始化。"; break; }
                        stdout = await web.CoreWebView2.ExecuteScriptAsync(@"JSON.stringify({installed:!!window.__gptAgentObserver,assistantRoleNodes:document.querySelectorAll('[data-message-author-role=""assistant""]').length,assistantPre:document.querySelectorAll('[data-message-author-role=""assistant""] pre').length,allPre:document.querySelectorAll('pre').length,mainNodes:document.querySelectorAll('main').length,bodyReady:!!document.body,url:location.href})");
                        break;
                    case "dom":
                        if (web.CoreWebView2 is null) { exitCode = 6; stderr = "WebView2 尚未初始化。"; break; }
                        stdout = await web.CoreWebView2.ExecuteScriptAsync(@"JSON.stringify((()=>{const attrs=e=>({tag:e.tagName,id:e.id||'',className:typeof e.className==='string'?e.className.slice(0,160):'',testid:e.getAttribute('data-testid'),role:e.getAttribute('role'),author:e.getAttribute('data-message-author-role'),aria:e.getAttribute('aria-label')});const pres=[...document.querySelectorAll('pre')].slice(-12).map((p,i)=>{let a=p,anc=[];for(let n=0;n<7&&a;n++,a=a.parentElement)anc.push(attrs(a));return {index:i,ancestors:anc};});const roleNodes=[...document.querySelectorAll('[data-message-author-role]')].slice(-20).map(attrs);const testNodes=[...document.querySelectorAll('[data-testid*=""conversation-turn""]')].slice(-20).map(attrs);return {url:location.href,readyState:document.readyState,mainCount:document.querySelectorAll('main').length,preCount:document.querySelectorAll('pre').length,authorRoleCount:document.querySelectorAll('[data-message-author-role]').length,authorRoles:[...new Set([...document.querySelectorAll('[data-message-author-role]')].map(e=>e.getAttribute('data-message-author-role')))],preAncestors:pres,roleNodes,testNodes};})())");
                        break;
                    case "queue":
                        stdout = $"正在执行：{(isExecuting ? "是" : "否")}\r\n待执行：{(pending is null ? 0 : 1)}\r\n排队数量：{queuedTasks.Count}\r\n队列暂停：{(queuePaused ? "是" : "否")}\r\n最近任务：{lastTaskId ?? "无"}";
                        break;
                    case "last-error":
                        stdout = lastErrorDetail;
                        break;
                    case "logs":
                        stdout = persistentLog.ReadRecentLines(80);
                        if (string.IsNullOrWhiteSpace(stdout)) stdout = "暂无日志。";
                        break;
                    case "version":
                        var assembly = typeof(MainForm).Assembly;
                        stdout = $"程序集：{assembly.GetName().Name}\r\n版本：{assembly.GetName().Version}\r\n运行时：{Environment.Version}\r\n系统：{Environment.OSVersion}";
                        break;
                    default:
                        exitCode = 2;
                        stderr = $"未知命令：{command}\r\n输入 help 查看可用命令。";
                        break;
                }
            }
        }
        catch (Exception ex)
        {
            exitCode = 1;
            stderr = ex.GetType().Name + ": " + ex.Message;
            lastErrorDetail = DateTimeOffset.Now.ToString("O") + "\r\n" + ex;
        }
        timer.Stop();
        diagnosticOutputBox.Text = $"命令：{command}\r\n执行时间：{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff}\r\n耗时：{timer.ElapsedMilliseconds} ms\r\n返回码：{exitCode}\r\n\r\n[标准输出]\r\n{(string.IsNullOrEmpty(stdout) ? "(空)" : stdout)}\r\n\r\n[错误输出]\r\n{(string.IsNullOrEmpty(stderr) ? "(无)" : stderr)}";
        AppendLog($"诊断命令 {command} 完成，返回码 {exitCode}，耗时 {timer.ElapsedMilliseconds} ms");
    }

    private void ReadAndInspectClipboard()
    {
        if (!allowClipboardRead.Checked)
        {
            clipboardPreviewBox.Text = "读取已阻止：请先勾选“允许本地助手读取剪贴板”，再手动点击读取。";
            AppendLog("剪贴板读取被拒绝：用户未开启读取开关");
            return;
        }
        try
        {
            if (!Clipboard.ContainsText())
            {
                clipboardPreviewBox.Text = "剪贴板中没有文本内容。";
                return;
            }
            string content = Clipboard.GetText();
            const int maxChars = 200000;
            bool truncated = content.Length > maxChars;
            string preview = truncated ? content[..maxChars] : content;
            string inspection = "内容类型：文本\r\n字符数：" + content.Length + "\r\n";
            try
            {
                using var doc = JsonDocument.Parse(content);
                var root = doc.RootElement;
                string protocol = root.TryGetProperty("protocol", out var p) ? p.GetString() ?? "" : "";
                int version = root.TryGetProperty("version", out var v) && v.TryGetInt32(out int n) ? n : -1;
                string type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "" : "";
                string taskId = root.TryGetProperty("task_id", out var id) ? id.GetString() ?? "" : "";
                bool valid = protocol == "gpt-local-agent" && version == 1 &&
                    Guid.TryParse(taskId, out _) && !string.IsNullOrWhiteSpace(type);
                inspection += valid
                    ? $"协议检查：通过（gpt-local-agent v1）\r\n任务类型：{type}\r\n任务编号：{taskId}\r\n注意：仅检查，不会执行。\r\n"
                    : "协议检查：不匹配或字段不完整；内容不会执行。\r\n";
            }
            catch (JsonException)
            {
                inspection += "协议检查：不是单个有效 JSON 对象；内容仅供查看。\r\n";
            }
            clipboardPreviewBox.Text = inspection + "\r\n----- 剪贴板内容 -----\r\n" + preview +
                (truncated ? "\r\n\r\n[预览已截断；原剪贴板内容未修改]" : "");
            AppendLog($"用户手动读取剪贴板：{content.Length} 字符；仅预览和校验，未执行");
        }
        catch (Exception ex)
        {
            lastErrorDetail = DateTimeOffset.Now.ToString("O") + "\r\n" + ex;
            clipboardPreviewBox.Text = "读取剪贴板失败：\r\n" + ex.Message;
            AppendLog("读取剪贴板失败：" + ex.Message);
        }
    }
}
