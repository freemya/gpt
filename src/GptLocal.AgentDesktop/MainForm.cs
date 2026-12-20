using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GptLocal.AgentDesktop;

internal sealed class MainForm : Form
{
    private readonly WebView2 web = new() { Dock = DockStyle.Fill };
    private readonly LocalAgentService agent = new();
    private readonly TextBox taskBox = new()
    {
        Multiline = true, Dock = DockStyle.Fill, ReadOnly = true,
        ScrollBars = ScrollBars.Both, Font = new Font("Consolas", 9)
    };
    private readonly TextBox resultBox = new()
    {
        Multiline = true, Dock = DockStyle.Fill, ReadOnly = true,
        ScrollBars = ScrollBars.Both, Font = new Font("Consolas", 9)
    };
    private readonly Label status = new() { AutoSize = true, Text = "正在初始化 ChatGPT 网页…" };
    private readonly Label rootLabel = new() { AutoSize = true };
    private const string AssistantLauncher = @"(()=>{const id='gpt-local-agent-launcher';const install=()=>{if(!document.body||document.getElementById(id))return;const b=document.createElement('button');b.id=id;b.type='button';b.textContent='✦ 本地助手';b.title='打开或收起 GPT 本地助手（Ctrl+Shift+Space）';b.style.cssText='position:fixed;right:22px;bottom:22px;z-index:2147483647;border:1px solid rgba(255,255,255,.2);border-radius:999px;padding:12px 18px;background:linear-gradient(135deg,#343541,#202123);color:#fff;font:600 14px Segoe UI,sans-serif;letter-spacing:.2px;box-shadow:0 8px 28px rgba(0,0,0,.32);cursor:pointer;transition:transform .16s ease,box-shadow .16s ease,background .16s ease';b.onmouseenter=()=>{b.style.transform='translateY(-2px)';b.style.boxShadow='0 12px 32px rgba(0,0,0,.42)';b.style.background='linear-gradient(135deg,#454654,#292a31)';};b.onmouseleave=()=>{b.style.transform='none';b.style.boxShadow='0 8px 28px rgba(0,0,0,.32)';b.style.background='linear-gradient(135deg,#343541,#202123)';};b.onclick=()=>window.chrome.webview.postMessage({kind:'toggle-assistant'});document.body.appendChild(b);};install();new MutationObserver(install).observe(document.documentElement,{childList:true,subtree:true});})();";
    private readonly Button run = new() { Text = "执行本地任务", Width = 120, Height = 34, Enabled = false };
    private readonly Button copy = new() { Text = "复制助手协议", Width = 110, Height = 32 };
    private readonly Button choose = new() { Text = "工作目录…", Width = 100, Height = 32 };
    private readonly Button sendBack = new() { Text = "回传结果到 ChatGPT", Dock = DockStyle.Fill, Enabled = false };
    private readonly CheckBox autoSend = new() { Text = "回传后自动发送", AutoSize = true };
    private readonly Panel side = new()
    {
        Dock = DockStyle.Fill, Padding = new Padding(10),
        BackColor = Color.FromArgb(27, 32, 42)
    };
    private readonly SplitContainer split = new()
    {
        // Do not set panel minimum sizes here: WinForms creates this control
        // before the form has its final width, which can make SplitterDistance
        // invalid and crash the application during startup.
        Dock = DockStyle.Fill, Orientation = Orientation.Vertical,
        SplitterWidth = 5
    };

    private JsonObject? pending;
    private string? lastResult;
    private bool assistantVisible;
    private readonly string profile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "GPTLocalAgent", "WebView2");

    private const string Observer = @"(()=>{if(window.__gptAgentObserver)return;window.__gptAgentObserver=true;const seen=new Set();const selector='pre code[class*=""language-local-agent-task""],code[class*=""language-local-agent-task""],pre[class*=""language-local-agent-task""]';let queued=false;const scan=()=>{queued=false;document.querySelectorAll(selector).forEach(el=>{const raw=(el.innerText||el.textContent||'').trim();if(!raw||seen.has(raw))return;try{const task=JSON.parse(raw);if(task&&typeof task.type==='string'){seen.add(raw);window.chrome.webview.postMessage({kind:'local-agent-task',task});}}catch{}});};const schedule=()=>{if(queued)return;queued=true;queueMicrotask(scan);};new MutationObserver(schedule).observe(document.documentElement,{childList:true,subtree:true,characterData:true,attributes:true,attributeFilter:['class']});schedule();})();";

    public MainForm()
    {
        Text = "GPT 本地电脑助手";
        MinimumSize = new Size(1000, 680);
        Size = new Size(1500, 920);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(20, 24, 32);
        ForeColor = Color.Gainsboro;

        KeyPreview = true;

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 10,
            BackColor = Color.FromArgb(27, 32, 42)
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 62));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        layout.Controls.Add(new Label
        {
            Text = "本地小助手", Dock = DockStyle.Fill,
            Font = new Font("Microsoft YaHei UI", 12, FontStyle.Bold),
            ForeColor = Color.White
        }, 0, 0);
        rootLabel.Text = "工作目录：" + agent.Root;
        rootLabel.ForeColor = Color.LightSkyBlue;
        layout.Controls.Add(rootLabel, 0, 1);

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        buttons.Controls.Add(copy);
        buttons.Controls.Add(choose);
        layout.Controls.Add(buttons, 0, 2);
        layout.Controls.Add(new Label
        {
            Text = "自动捕获的任务", Dock = DockStyle.Fill,
            ForeColor = Color.LightSkyBlue
        }, 0, 3);
        layout.Controls.Add(taskBox, 0, 4);
        layout.Controls.Add(run, 0, 5);
        layout.Controls.Add(resultBox, 0, 6);
        layout.Controls.Add(sendBack, 0, 7);
        layout.Controls.Add(autoSend, 0, 8);
        layout.Controls.Add(status, 0, 9);
        side.Controls.Add(layout);

        split.Panel1.Controls.Add(web);
        split.Panel2.Controls.Add(side);
        split.Panel2Collapsed = true;
        Controls.Add(split);

        copy.Click += (_, _) =>
        {
            Clipboard.SetText(agent.Protocol);
            status.Text = "协议已复制，请粘贴到 ChatGPT 对话";
        };
        choose.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog
            {
                SelectedPath = agent.Root,
                Description = "选择小助手允许访问的根目录"
            };
            if (d.ShowDialog(this) == DialogResult.OK)
            {
                agent.SetRoot(d.SelectedPath);
                rootLabel.Text = "本地目录：" + agent.Root;
                status.Text = "工作目录已更新";
            }
        };
        run.Click += async (_, _) => await ExecutePending();
        sendBack.Click += async (_, _) => await ReturnResult(autoSend.Checked);
        Shown += async (_, _) =>
        {
            // Apply constraints only after the form has its real, laid-out size.
            split.Panel1MinSize = 600;
            split.Panel2MinSize = 350;
            await InitWeb();
        };
    }

    private void ToggleAssistant()
    {
        assistantVisible = !assistantVisible;
        split.Panel2Collapsed = !assistantVisible;
        if (assistantVisible)
        {
            int maxDistance = split.ClientSize.Width
                - split.Panel2MinSize - split.SplitterWidth;
            int desiredDistance = split.ClientSize.Width - 410;
            split.SplitterDistance = Math.Clamp(
                desiredDistance, split.Panel1MinSize, maxDistance);
            status.Text = pending is null ? "本地助手已展开" : "已捕获待处理任务";
        }
        else
        {
            status.Text = "ChatGPT 对话模式";
        }
    }

    private async Task InitWeb()
    {
        try
        {
            Directory.CreateDirectory(profile);
            var env = await CoreWebView2Environment.CreateAsync(null, profile);
            await web.EnsureCoreWebView2Async(env);
            web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            web.CoreWebView2.WebMessageReceived += OnMessage;
            web.CoreWebView2.NavigationCompleted += async (_, e) =>
            {
                if (e.IsSuccess)
                {
                    await web.CoreWebView2.ExecuteScriptAsync(AssistantLauncher);
                    await web.CoreWebView2.ExecuteScriptAsync(Observer);
                    status.Text = "ChatGPT 已打开，请正常登录";
                }
                else status.Text = "网页加载失败：" + e.WebErrorStatus;
            };
            web.Source = new Uri("https://chatgpt.com/");
        }
        catch (Exception ex)
        {
            status.Text = "WebView2 初始化失败：" + ex.Message;
            MessageBox.Show(this,
                "需要 Microsoft Edge WebView2 Runtime。\n" + ex.Message,
                "初始化失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var m = JsonNode.Parse(e.WebMessageAsJson) as JsonObject;
            if (m?["kind"]?.GetValue<string>() == "toggle-assistant")
            {
                ToggleAssistant();
                return;
            }
            if (m?["kind"]?.GetValue<string>() != "local-agent-task" ||
                m["task"] is not JsonObject t) return;

            pending = (JsonObject)t.DeepClone();
            taskBox.Text = pending.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            run.Enabled = true;
            status.Text = "已捕获 ChatGPT 本地任务";
            if (!assistantVisible) ToggleAssistant();
        }
        catch (Exception ex) { status.Text = "任务解析失败：" + ex.Message; }
    }

    private async Task ExecutePending()
    {
        if (pending is null) return;
        run.Enabled = false;
        try
        {
            lastResult = await agent.RunAsync(
                pending,
                msg => MessageBox.Show(this, msg, "本地操作确认",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes,
                CancellationToken.None);
            resultBox.Text = lastResult;
            Clipboard.SetText(lastResult);
            sendBack.Enabled = true;
            pending = null;
            taskBox.Clear();
            status.Text = "执行完成，结果可回传 ChatGPT";
        }
        catch (Exception ex)
        {
            resultBox.Text = ex.ToString();
            status.Text = "执行失败";
        }
        finally { run.Enabled = pending is not null; }
    }

    private async Task ReturnResult(bool send)
    {
        if (string.IsNullOrWhiteSpace(lastResult) || web.CoreWebView2 is null) return;
        string payload = "本地小助手执行结果（真实返回信息）：\n" + lastResult;
        string json = JsonSerializer.Serialize(payload);
        string script = @"(()=>{const text=" + json + @";const ed=Array.from(document.querySelectorAll('[contenteditable=""true""][role=""textbox""],textarea')).find(x=>x.getClientRects().length&&!x.disabled);if(!ed)return 'NO_EDITOR';ed.focus();if(ed.tagName==='TEXTAREA'){Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(ed,text);ed.dispatchEvent(new Event('input',{bubbles:true}));}else{document.execCommand('insertText',false,text);ed.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:text}));}if(" + (send ? "true" : "false") + @"){setTimeout(()=>{const b=Array.from(document.querySelectorAll('button')).find(x=>x.getClientRects().length&&(x.getAttribute('data-testid')==='send-button'||/send message|发送消息/i.test(x.getAttribute('aria-label')||'')));if(b&&!b.disabled)b.click();},300);}return 'OK';})();";
        string outcome = await web.CoreWebView2.ExecuteScriptAsync(script);
        if (outcome.Contains("NO_EDITOR"))
        {
            Clipboard.SetText(payload);
            status.Text = "找不到输入框，结果已复制，请手动粘贴";
        }
        else status.Text = send ? "结果已填入并尝试发送" : "结果已填入输入框，请检查后发送";
    }
}
