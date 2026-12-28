using System.Text.Json;
using System.Text.Json.Nodes;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace GptLocal.AgentDesktop;

internal sealed partial class MainForm : Form
{
    private const int WmNcCalcSize = 0x0083;
    private const int WmNcHitTest = 0x0084;
    private const int WmNcActivate = 0x0086;
    private const int WsThickFrame = 0x00040000;
    private const int WmNcLButtonDown = 0x00A1;
    private const int HtClient = 1;
    private const int HtCaption = 2;
    private const int HtLeft = 10;
    private const int HtRight = 11;
    private const int HtTop = 12;
    private const int HtTopLeft = 13;
    private const int HtTopRight = 14;
    private const int HtBottom = 15;
    private const int HtBottomLeft = 16;
    private const int HtBottomRight = 17;

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    private readonly Dictionary<Control, ResizeHitTestForwarder> resizeHitTestForwarders = new();
    private readonly HashSet<Control> resizeHookedContainers = new();

    // Child HWNDs receive WM_NCHITTEST directly; input messages do not bubble
    // to the parent form. Return HTTRANSPARENT in the resize bands so Windows
    // asks the top-level form to perform the actual resize hit test.
    private void InstallResizeHitTestForwarders(Control container)
    {
        if (resizeHookedContainers.Add(container))
            container.ControlAdded += (_, e) => InstallResizeHitTestForwarders(e.Control);

        foreach (Control child in container.Controls)
        {
            if (!resizeHitTestForwarders.ContainsKey(child))
            {
                var forwarder = new ResizeHitTestForwarder(this);
                resizeHitTestForwarders.Add(child, forwarder);
                forwarder.Attach(child);
            }

            InstallResizeHitTestForwarders(child);
        }
    }

    private bool IsResizeHitTestPoint(IntPtr lParam)
    {
        if (WindowState != FormWindowState.Normal ||
            !GetWindowRect(Handle, out RECT bounds))
            return false;

        long packed = lParam.ToInt64();
        int x = unchecked((short)(packed & 0xFFFF));
        int y = unchecked((short)((packed >> 16) & 0xFFFF));
        int edgeGrip = Math.Max(8, (int)Math.Round(8 * DeviceDpi / 96.0));
        int cornerGrip = Math.Max(24, (int)Math.Round(24 * DeviceDpi / 96.0));

        bool left = x >= bounds.Left && x < bounds.Left + cornerGrip;
        bool right = x < bounds.Right && x >= bounds.Right - cornerGrip;
        bool top = y >= bounds.Top && y < bounds.Top + cornerGrip;
        bool bottom = y < bounds.Bottom && y >= bounds.Bottom - cornerGrip;
        if ((left || right) && (top || bottom))
            return true;

        return (x >= bounds.Left && x < bounds.Left + edgeGrip) ||
               (x < bounds.Right && x >= bounds.Right - edgeGrip) ||
               (y >= bounds.Top && y < bounds.Top + edgeGrip) ||
               (y < bounds.Bottom && y >= bounds.Bottom - edgeGrip);
    }

    private sealed class ResizeHitTestForwarder : NativeWindow
    {
        private readonly MainForm owner;

        public ResizeHitTestForwarder(MainForm owner) => this.owner = owner;

        public void Attach(Control control)
        {
            control.HandleCreated += OnHandleCreated;
            control.HandleDestroyed += OnHandleDestroyed;
            control.Disposed += OnDisposed;
            if (control.IsHandleCreated)
                AssignHandle(control.Handle);
        }

        private void OnHandleCreated(object? sender, EventArgs e)
        {
            if (sender is Control control)
            {
                if (Handle != IntPtr.Zero)
                    ReleaseHandle();
                AssignHandle(control.Handle);
            }
        }

        private void OnHandleDestroyed(object? sender, EventArgs e)
        {
            if (Handle != IntPtr.Zero)
                ReleaseHandle();
        }

        private void OnDisposed(object? sender, EventArgs e)
        {
            if (Handle != IntPtr.Zero)
                ReleaseHandle();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WmNcHitTest && owner.IsResizeHitTestPoint(m.LParam))
            {
                m.Result = new IntPtr(-1); // HTTRANSPARENT: continue hit testing at the parent.
                return;
            }

            base.WndProc(ref m);
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            // Keep the custom borderless appearance, but add the native sizing style
            // required by Windows to execute HT* resize hit tests.
            cp.Style |= WsThickFrame;
            return cp;
        }
    }

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

    protected override void WndProc(ref Message m)
    {
        // Windows 10 custom-frame pattern: remove the standard non-client frame.
        // Returning zero for WM_NCCALCSIZE with wParam=TRUE makes the whole
        // window client area; the resize border is then supplied by WM_NCHITTEST.
        if (m.Msg == WmNcCalcSize && m.WParam != IntPtr.Zero)
        {
            m.Result = IntPtr.Zero;
            return;
        }

        // Prevent Windows from repainting the non-client frame on activation.
        // This is the Win32 custom-frame pattern; it avoids the grey frame
        // returning when the window gains or loses focus.
        if (m.Msg == WmNcActivate)
        {
            m.LParam = new IntPtr(-1);
            base.WndProc(ref m);
            return;
        }

        // Hit-test all eight edges/corners so native Windows resize and snap
        // behavior remains available with FormBorderStyle.None.
        if (m.Msg == WmNcHitTest)
        {
            // Let WinForms/DefWindowProc perform its normal hit test first.
            // Then replace client-area hits with native resize hit codes.
            // This ordering follows established WinForms borderless-resize
            // implementations and keeps the OS cursor feedback in sync.
            base.WndProc(ref m);

            if (WindowState != FormWindowState.Normal ||
                !GetWindowRect(Handle, out RECT bounds))
                return;

            // WM_NCHITTEST packs signed screen coordinates into two 16-bit values.
            int packed = unchecked((int)m.LParam.ToInt64());
            int x = unchecked((short)(packed & 0xFFFF));
            int y = unchecked((short)((packed >> 16) & 0xFFFF));
            int edgeGrip = Math.Max(8, (int)Math.Round(8 * DeviceDpi / 96.0));
            int cornerGrip = Math.Max(24, (int)Math.Round(24 * DeviceDpi / 96.0));

            // Rounded Form.Region clips the extreme corner pixels. Use a wider
            // corner hit-test square so the remaining visible part of each
            // rounded arc still returns a diagonal native resize code.
            bool cornerLeft = x >= bounds.Left && x < bounds.Left + cornerGrip;
            bool cornerRight = x < bounds.Right && x >= bounds.Right - cornerGrip;
            bool cornerTop = y >= bounds.Top && y < bounds.Top + cornerGrip;
            bool cornerBottom = y < bounds.Bottom && y >= bounds.Bottom - cornerGrip;

            int cornerHit = cornerTop
                ? (cornerLeft ? HtTopLeft : cornerRight ? HtTopRight : HtClient)
                : cornerBottom
                    ? (cornerLeft ? HtBottomLeft : cornerRight ? HtBottomRight : HtClient)
                    : HtClient;
            if (cornerHit != HtClient)
            {
                m.Result = (IntPtr)cornerHit;
                return;
            }

            bool left = x >= bounds.Left && x < bounds.Left + edgeGrip;
            bool right = x < bounds.Right && x >= bounds.Right - edgeGrip;
            bool top = y >= bounds.Top && y < bounds.Top + edgeGrip;
            bool bottom = y < bounds.Bottom && y >= bounds.Bottom - edgeGrip;
            if (left || right || top || bottom)
            {
                int hit = top ? HtTop : bottom ? HtBottom : left ? HtLeft : HtRight;
                m.Result = (IntPtr)hit;
                return;
            }
            return;
        }

        base.WndProc(ref m);
    }

    private sealed record WindowSizeSettings(int Width, int Height);

    private static string WindowSizeSettingsPath =>
        Path.Combine(AppContext.BaseDirectory, "window-size.json");

    private Size LoadWindowSize()
    {
        try
        {
            string path = WindowSizeSettingsPath;
            if (!File.Exists(path)) return new Size(1660, 960);
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("窗口尺寸设置文件是符号链接或重解析点，已拒绝读取。");

            var saved = JsonSerializer.Deserialize<WindowSizeSettings>(File.ReadAllText(path));
            if (saved is null || saved.Width < MinimumSize.Width || saved.Height < MinimumSize.Height ||
                saved.Width > 10000 || saved.Height > 10000)
                return new Size(1660, 960);

            return new Size(saved.Width, saved.Height);
        }
        catch (FileNotFoundException) { return new Size(1660, 960); }
        catch (DirectoryNotFoundException) { return new Size(1660, 960); }
        catch (Exception ex)
        {
            AppendLog("读取窗口尺寸设置失败，使用默认尺寸：" + ex.Message);
            return new Size(1660, 960);
        }
    }

    private void SaveWindowSize()
    {
        if (WindowState != FormWindowState.Normal || IsDisposed) return;

        string path = WindowSizeSettingsPath;
        string? temporary = null;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("窗口尺寸设置文件是符号链接或重解析点，已拒绝覆盖。");

            var settings = new WindowSizeSettings(Width, Height);
            temporary = path + ".tmp-" + Guid.NewGuid().ToString("N");
            File.WriteAllText(temporary, JsonSerializer.Serialize(settings));
            if (File.Exists(path)) File.Replace(temporary, path, null);
            else File.Move(temporary, path);
            temporary = null;
        }
        catch (Exception ex)
        {
            AppendLog("保存窗口尺寸设置失败：" + ex.Message);
        }
        finally
        {
            if (temporary is not null && File.Exists(temporary))
            {
                try { File.Delete(temporary); } catch { }
            }
        }
    }

    private void BeginWindowDrag()
    {
        ReleaseCapture();
        _ = SendMessage(Handle, WmNcLButtonDown, (IntPtr)HtCaption, IntPtr.Zero);
    }

    // Make every non-button part of the title bar draggable. Buttons keep
    // their normal click behavior because they are deliberately not hooked.
    private void InstallWindowDragHandlers(Control control)
    {
        if (control is Button)
            return;

        control.MouseDown += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                BeginWindowDrag();
        };

        foreach (Control child in control.Controls)
            InstallWindowDragHandlers(child);
    }

    private static readonly Color AppBg = Color.FromArgb(10, 17, 32);
    private static readonly Color PanelBg = Color.FromArgb(22, 34, 54);
    private static readonly Color Raised = Color.FromArgb(35, 54, 81);
    private static readonly Color Border = Color.FromArgb(55, 76, 105);
    private static readonly Color Muted = Color.FromArgb(165, 185, 214);
    private static readonly Color Accent = Color.FromArgb(105, 174, 255);

    private readonly WebView2 web = new() { Dock = DockStyle.Fill };
    private readonly LocalAgentService agent = new();
    private readonly TextBox taskBox = MakeOutputBox();
    private readonly TextBox resultBox = MakeOutputBox();
    private readonly TextBox logBox = MakeOutputBox();
    private readonly PersistentLog persistentLog = new();
    private readonly Button openLogs = MakeButton("打开日志目录");
    private readonly Label status = MakeLabel("正在初始化 ChatGPT 网页…", Muted);
    private readonly Label rootLabel = MakeLabel("", Accent);
    private readonly Label taskState = MakeLabel("等待任务", Muted);
    private readonly Button autoRunToggle = MakeButton("自动运行：开", true);
    private readonly Button run = MakeButton("手动执行");
    private readonly Button pauseQueue = MakeButton("Ⅱ  暂停队列");
    private readonly Button emergencyStop = MakeButton("■  急停");
    private readonly ComboBox clickInterval = MakeOptionCombo();
    private readonly ComboBox clickMode = MakeOptionCombo();
    private readonly ComboBox clickCount = MakeOptionCombo();
    private readonly TaskStateStore taskStates = new();
    private CancellationTokenSource? activeTaskCancellation;
    private Task? activeExecutionTask;
    private bool closeAfterExecution;
    private bool closingRequested;
    private volatile bool queuePaused;
    private TaskCompletionSource<bool> queueResumeSignal = CreateCompletedQueueSignal();
    private bool isExecuting;
    private bool autoRunEnabled = true;
    private bool autoRunScheduled;
    private readonly Button copy = MakeButton("复制助手协议");
    private readonly Button choose = MakeButton("选择工作目录");
    private readonly Button sendBack = MakeButton("回传到 ChatGPT");
    private readonly Button toggleConsole = MakeButton("隐藏控制台");
    private readonly Button toggleSidebar = MakeButton("显示侧栏");
    private Control? sidebarControl;
    private bool sidebarVisible = false;
    private readonly Button localAssistant = MakeButton("✦ 本地助手", true);
    private readonly Panel consolePanel = new() { Dock = DockStyle.Fill, BackColor = PanelBg, Padding = new Padding(14), Margin = new Padding(6) };
    private readonly Panel webCard = new() { Dock = DockStyle.Fill, BackColor = PanelBg, Padding = new Padding(6), Margin = new Padding(6) };
    private readonly TableLayoutPanel shell = new() { Dock = DockStyle.Fill, BackColor = AppBg, ColumnCount = 1, RowCount = 2 };
    private readonly TableLayoutPanel body = new() { Dock = DockStyle.Fill, BackColor = AppBg, ColumnCount = 3, RowCount = 1, Padding = new Padding(8) };
    private readonly ListBox projectList = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, BackColor = PanelBg, ForeColor = Color.Gainsboro, Font = new Font("Segoe UI", 9), IntegralHeight = false };
    private readonly string profile = LocalAgentService.WebViewProfilePath;

    private JsonObject? pending;
    private string? lastResult;
    private string? lastTaskId;
    private string? lastResultTaskId;
    private readonly Queue<JsonObject> queuedTasks = new();
    private bool consoleVisible = false;
    private readonly HashSet<string> receivedTaskIds = new(StringComparer.Ordinal);

    private const string Observer = @"(()=>{try{if(window.__gptAgentObserver){window.chrome.webview.postMessage({kind:'observer-ready',detail:'already-installed'});return;}window.__gptAgentObserver=true;const seenIds=new Set();let queued=false;let lastCount=-1;let scanCount=0;const report=(kind,extra={})=>{try{window.chrome.webview.postMessage(Object.assign({kind},extra));}catch{}};const scan=()=>{queued=false;scanCount++;const blocks=[...document.querySelectorAll('[data-message-author-role=assistant] pre')];if(blocks.length!==lastCount){lastCount=blocks.length;report('observer-status',{assistantBlocks:blocks.length,scanCount});}for(const pre of blocks){const el=pre.querySelector('code')||pre;const raw=(el.innerText||el.textContent||'').trim();if(!raw)continue;let task;try{task=JSON.parse(raw);}catch{continue;}if(!task||task.protocol!=='gpt-local-agent'||task.version!==1||typeof task.task_id!=='string'||typeof task.type!=='string')continue;const id=task.task_id.trim();if(!id||seenIds.has(id))continue;try{window.chrome.webview.postMessage({kind:'local-agent-task',task});seenIds.add(id);if(seenIds.size>500)seenIds.delete(seenIds.values().next().value);report('observer-captured',{taskId:id,type:task.type});}catch(error){report('observer-error',{message:String(error)});}}};const schedule=()=>{if(queued)return;queued=true;Promise.resolve().then(scan);};const observer=new MutationObserver(schedule);if(!document.documentElement){report('observer-error',{message:'documentElement not available'});return;}observer.observe(document.documentElement,{childList:true,subtree:true,characterData:true});report('observer-ready',{detail:'assistant-only observer installed'});schedule();window.addEventListener('pageshow',schedule);window.addEventListener('focus',schedule); }catch(error){try{window.chrome.webview.postMessage({kind:'observer-error',message:String(error)});}catch{}}})();";

    public MainForm()
    {
        Text = "GPT Local Agent";
        FormBorderStyle = FormBorderStyle.None;
        MinimumSize = new Size(1180, 720);
        Size = LoadWindowSize();
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = AppBg;
        ForeColor = Color.White;
        Icon = CreateRoundedIcon(System.Drawing.Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application, 7);
        Font = new Font("Segoe UI", 9F);
        KeyPreview = true;

        BuildConsole();
        logBox.Text = persistentLog.ReadRecentLines(250);
        AppendLog("程序启动；日志目录：" + persistentLog.DirectoryPath);

        shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        shell.Controls.Add(BuildTopBar(), 0, 0);
        shell.Controls.Add(body, 0, 1);
        Controls.Add(shell);
        InstallResizeHitTestForwarders(this);
        // Do not clip the form to a rounded Region: that would remove the
        // corner pixels needed by the native resize hit-test zones.

        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 258));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 360));
        var sidebar = BuildSidebar();
        sidebar.Margin = new Padding(6);
        webCard.Controls.Add(web);
        ApplyRounded(webCard, 16);
        sidebarControl = sidebar;
        body.Controls.Add(sidebar, 0, 0);
        body.Controls.Add(webCard, 1, 0);
        body.Controls.Add(consolePanel, 2, 0);
        // Start in focused chat mode: both side panels are collapsed and can be reopened from the top bar.
        body.ColumnStyles[0].Width = 0;
        body.ColumnStyles[0].SizeType = SizeType.Absolute;
        sidebar.Visible = false;
        body.ColumnStyles[2].Width = 0;
        body.ColumnStyles[2].SizeType = SizeType.Absolute;
        consolePanel.Visible = false;
        toggleConsole.Text = "显示控制台";
        toggleSidebar.Text = "显示侧栏";

        // Round the complete outer form while retaining the native resize frame.
        ApplyRounded(this, 14);

        toggleConsole.Click += (_, _) => ToggleConsole();
        toggleSidebar.Click += (_, _) => ToggleSidebar();
        localAssistant.Click += (_, _) => ToggleConsole();
        copy.Click += (_, _) =>
        {
            Clipboard.SetText(agent.Protocol);
            SetStatus("助手协议已复制，粘贴到 ChatGPT 对话即可");
            AppendLog("已复制本地助手协议");
        };
        choose.Click += (_, _) =>
        {
            using var d = new FolderBrowserDialog { SelectedPath = agent.Root, Description = "选择本地助手允许访问的工作目录" };
            if (d.ShowDialog(this) == DialogResult.OK)
            {
                try
                {
                    agent.SetRoot(d.SelectedPath);
                    rootLabel.Text = agent.Root;
                    AppendLog("工作目录已切换：" + agent.Root);
                    SetStatus("工作目录已更新");
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "工作目录未更改", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    SetStatus("工作目录选择被安全策略拒绝");
                }
            }
        };
        autoRunToggle.Click += (_, _) => ToggleAutoRun();
        run.Click += async (_, _) => await StartExecution();
        pauseQueue.Click += (_, _) => ToggleQueuePause();
        emergencyStop.Click += (_, _) => EmergencyStop();
        sendBack.Click += async (_, _) => await ReturnResult(true);
        openLogs.Click += (_, _) =>
        {
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo { FileName = persistentLog.DirectoryPath, UseShellExecute = true }); }
            catch (Exception ex) { SetStatus("无法打开日志目录：" + ex.Message); }
        };
        ResizeEnd += (_, _) => SaveWindowSize();
        FormClosing += (_, e) =>
        {
            SaveWindowSize();
            closingRequested = true;
            SetQueuePaused(true);
            if (activeExecutionTask is { IsCompleted: false })
            {
                e.Cancel = true;
                activeTaskCancellation?.Cancel();
                if (!closeAfterExecution)
                {
                    closeAfterExecution = true;
                    _ = CloseWhenExecutionStopsAsync();
                }
            }
        };
        FormClosed += (_, _) => persistentLog.Dispose();
        KeyDown += (_, e) =>
        {
            if (e.Control && e.Shift && e.KeyCode == Keys.Space) { ToggleConsole(); e.Handled = true; }
            if (e.Control && e.Shift && e.KeyCode == Keys.B) { ToggleSidebar(); e.Handled = true; }
        };
        Shown += async (_, _) => await InitWeb();
    }

    private Control BuildTopBar()
    {
        var bar = new Panel { Dock = DockStyle.Fill, BackColor = AppBg, Padding = new Padding(20, 0, 16, 0), Margin = new Padding(8, 6, 8, 4) };
        
        var brand = MakeLabel("✦  GPT LOCAL AGENT", Color.White, 11, true);
        brand.Dock = DockStyle.Left;
        brand.Width = 245;
        var right = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 610, FlowDirection = FlowDirection.RightToLeft, WrapContents = false, BackColor = AppBg, Padding = new Padding(0, 10, 0, 0) };
        var windowButtons = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 144, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, BackColor = AppBg, Padding = new Padding(0, 10, 0, 0) };
        Button MakeWindowButton(string glyph, string hint)
        {
            var b = new Button
            {
                Text = glyph, Width = 42, Height = 34, Margin = new Padding(2, 0, 2, 0),
                FlatStyle = FlatStyle.Flat, BackColor = AppBg, ForeColor = Color.FromArgb(220, 230, 244),
                Font = new Font("Segoe UI Symbol", 11F, FontStyle.Regular), Cursor = Cursors.Hand,
                TabStop = false, UseVisualStyleBackColor = false, TextAlign = ContentAlignment.MiddleCenter
            };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = Color.FromArgb(42, 59, 84);
            b.FlatAppearance.MouseDownBackColor = Color.FromArgb(55, 76, 106);
            b.AccessibleName = hint;
            b.AccessibleDescription = hint;
            return b;
        }
        var minimize = MakeWindowButton("—", "最小化");
        var maximize = MakeWindowButton("□", "最大化");
        var close = MakeWindowButton("×", "关闭");
        close.ForeColor = Color.FromArgb(245, 220, 224);
        close.FlatAppearance.MouseOverBackColor = Color.FromArgb(196, 55, 68);
        close.FlatAppearance.MouseDownBackColor = Color.FromArgb(155, 38, 50);
        minimize.Click += (_, _) => WindowState = FormWindowState.Minimized;
        maximize.Click += (_, _) =>
        {
            WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
            maximize.Text = WindowState == FormWindowState.Maximized ? "❐" : "□";
            maximize.AccessibleName = WindowState == FormWindowState.Maximized ? "还原" : "最大化";
        };
        close.Click += (_, _) => Close();
        windowButtons.Controls.Add(minimize);
        windowButtons.Controls.Add(maximize);
        windowButtons.Controls.Add(close);
        toggleConsole.Width = 142;
        toggleSidebar.Width = 120;
        localAssistant.Width = 112;
        localAssistant.BackColor = Color.FromArgb(126, 82, 224);
        localAssistant.FlatAppearance.BorderColor = Color.FromArgb(151, 112, 242);
        localAssistant.FlatAppearance.MouseOverBackColor = Color.FromArgb(143, 99, 239);
        localAssistant.FlatAppearance.MouseDownBackColor = Color.FromArgb(104, 66, 190);
        right.Controls.Add(toggleConsole);
        right.Controls.Add(toggleSidebar);
        right.Controls.Add(localAssistant);
        var live = MakeLabel("●  CHATGPT WEB", Color.FromArgb(116, 205, 157), 9, true);
        live.TextAlign = ContentAlignment.MiddleRight;
        live.Width = 140;
        right.Controls.Add(live);
        var title = MakeLabel("工作台  /  本地自动化", Muted, 9);
        title.Dock = DockStyle.Fill;
        title.TextAlign = ContentAlignment.MiddleLeft;
        bar.Controls.Add(title);
        bar.Controls.Add(right);
        bar.Controls.Add(windowButtons);
        bar.Controls.Add(brand);
        InstallWindowDragHandlers(bar);
        return bar;
    }

    private Control BuildSidebar()
    {
        var panel = new Panel { Dock = DockStyle.Fill, BackColor = PanelBg, Padding = new Padding(17) };
        ApplyRounded(panel, 16);
        ApplyRounded(projectList, 9);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 8, BackColor = PanelBg };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 25));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));
        grid.Controls.Add(MakeLabel("PROJECTS", Muted, 9, true), 0, 0);
        grid.Controls.Add(MakeLabel("当前工作区", Color.White, 10, true), 0, 1);
        projectList.Items.Add("◈  GPT 本地助手");
        projectList.Items.Add("   当前工作目录");
        projectList.SelectedIndex = 0;
        grid.Controls.Add(projectList, 0, 2);
        choose.Dock = DockStyle.Fill;
        grid.Controls.Add(choose, 0, 3);
        copy.Dock = DockStyle.Fill;
        grid.Controls.Add(copy, 0, 4);
        rootLabel.Text = agent.Root;
        rootLabel.Dock = DockStyle.Fill;
        rootLabel.AutoEllipsis = true;
        grid.Controls.Add(rootLabel, 0, 5);
        grid.Controls.Add(MakeLabel("WORKSPACE", Muted, 8, true), 0, 6);
        grid.Controls.Add(MakeLabel("本地执行 · 文件协作", Color.FromArgb(120, 130, 148), 8), 0, 7);
        panel.Controls.Add(grid);
        return panel;
    }

    private void BuildConsole()
    {
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 14, BackColor = PanelBg, Padding = new Padding(2) };
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 32));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 25));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 27));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 43));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        grid.RowStyles.Add(new RowStyle(SizeType.Absolute, 24));
        grid.Controls.Add(MakeLabel("EXECUTION CONSOLE", Color.White, 10, true), 0, 0);
        grid.Controls.Add(MakeLabel("当前任务", Muted, 9, true), 0, 1);
        taskState.Text = "等待 ChatGPT 下发任务";
        grid.Controls.Add(taskState, 0, 2);
        StyleOutput(taskBox);
        grid.Controls.Add(taskBox, 0, 3);
        var executionBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = PanelBg, WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 3, 0, 0)
        };
        autoRunToggle.Width = 88;
        run.Width = 82;
        run.Enabled = false;
        pauseQueue.Width = 94;
        pauseQueue.Enabled = false;
        emergencyStop.Width = 66;
        emergencyStop.BackColor = Color.FromArgb(132, 48, 58);
        emergencyStop.FlatAppearance.BorderColor = Color.FromArgb(174, 76, 88);
        emergencyStop.FlatAppearance.MouseOverBackColor = Color.FromArgb(158, 57, 68);
        emergencyStop.FlatAppearance.MouseDownBackColor = Color.FromArgb(108, 38, 48);
        emergencyStop.Enabled = false;
        executionBar.Controls.Add(autoRunToggle);
        executionBar.Controls.Add(run);
        executionBar.Controls.Add(pauseQueue);
        executionBar.Controls.Add(emergencyStop);
        grid.Controls.Add(executionBar, 0, 4);

        clickInterval.Items.AddRange(new object[] { "0.5 秒", "1 秒", "5 秒", "10 秒" });
        clickInterval.SelectedIndex = 1;
        clickMode.Items.AddRange(new object[] { "左键", "右键", "双击" });
        clickMode.SelectedIndex = 0;
        clickCount.Items.AddRange(new object[] { "10 次", "100 次", "持续" });
        clickCount.SelectedIndex = 0;
        clickInterval.Width = 78;
        clickMode.Width = 72;
        clickCount.Width = 72;
        var clickOptionsBar = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = PanelBg, WrapContents = false,
            FlowDirection = FlowDirection.LeftToRight, Padding = new Padding(0, 3, 0, 0)
        };
        var intervalLabel = MakeLabel("间隔", Muted, 8, true); intervalLabel.Width = 30;
        var modeLabel = MakeLabel("按键", Muted, 8, true); modeLabel.Width = 30;
        var countLabel = MakeLabel("次数", Muted, 8, true); countLabel.Width = 30;
        clickOptionsBar.Controls.Add(intervalLabel);
        clickOptionsBar.Controls.Add(clickInterval);
        clickOptionsBar.Controls.Add(modeLabel);
        clickOptionsBar.Controls.Add(clickMode);
        clickOptionsBar.Controls.Add(countLabel);
        clickOptionsBar.Controls.Add(clickCount);
        ApplyRounded(clickOptionsBar, 9);
        ApplyRounded(clickInterval, 8);
        ApplyRounded(clickMode, 8);
        ApplyRounded(clickCount, 8);
        grid.Controls.Add(clickOptionsBar, 0, 5);

        grid.Controls.Add(MakeLabel("执行结果", Muted, 9, true), 0, 6);
        StyleOutput(resultBox);
        grid.Controls.Add(resultBox, 0, 7);
        sendBack.Dock = DockStyle.Fill;
        sendBack.Enabled = false;
        grid.Controls.Add(sendBack, 0, 8);
        grid.Controls.Add(MakeLabel("运行日志", Muted, 9, true), 0, 9);
        StyleOutput(logBox);
        grid.Controls.Add(logBox, 0, 10);
        grid.Controls.Add(status, 0, 11);
        openLogs.Dock = DockStyle.Fill;
        grid.Controls.Add(openLogs, 0, 12);
        grid.Controls.Add(MakeLabel("Ctrl + Shift + Space  ·  显示/隐藏控制台", Muted, 8), 0, 13);
        ApplyRounded(executionBar, 9);
        var tabs = new TabControl { Dock = DockStyle.Fill, BackColor = PanelBg, ForeColor = Color.White };
        var executionPage = new TabPage("执行") { BackColor = PanelBg, ForeColor = Color.White, Padding = new Padding(5) };
        executionPage.Controls.Add(grid);
        tabs.TabPages.Add(executionPage);
        tabs.TabPages.Add(BuildDiagnosticsPage());
        consolePanel.Controls.Add(tabs);
        ApplyRounded(consolePanel, 16);
        ApplyRounded(taskBox, 9);
        ApplyRounded(resultBox, 9);
        ApplyRounded(logBox, 9);
    }

    private void ToggleSidebar()
    {
        sidebarVisible = !sidebarVisible;
        body.ColumnStyles[0].Width = sidebarVisible ? 258 : 0;
        body.ColumnStyles[0].SizeType = SizeType.Absolute;
        if (sidebarControl is not null) sidebarControl.Visible = sidebarVisible;
        toggleSidebar.Text = sidebarVisible ? "隐藏侧栏" : "显示侧栏";
        SetStatus(sidebarVisible ? "工作区侧栏已展开" : "已切换到专注聊天模式");
    }

    private void ToggleConsole()
    {
        consoleVisible = !consoleVisible;
        body.ColumnStyles[2].Width = consoleVisible ? 360 : 0;
        body.ColumnStyles[2].SizeType = SizeType.Absolute;
        consolePanel.Visible = consoleVisible;
        toggleConsole.Text = consoleVisible ? "隐藏控制台" : "显示控制台";
        SetStatus(consoleVisible ? "执行控制台已展开" : "已切换到专注聊天模式");
    }

    private async Task InitWeb()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, profile);
            await web.EnsureCoreWebView2Async(env);
            web.CoreWebView2.Settings.AreDevToolsEnabled = false;
            web.CoreWebView2.WebMessageReceived += OnMessage;
            web.CoreWebView2.NavigationCompleted += async (_, e) =>
            {
                if (e.IsSuccess)
                {
                    await web.CoreWebView2.ExecuteScriptAsync(Observer);
                    SetStatus("ChatGPT 已连接 · 等待本地任务");
                }
                else { lastErrorDetail = DateTimeOffset.Now.ToString("O") + Environment.NewLine + "网页加载失败：" + e.WebErrorStatus; SetStatus("网页加载失败：" + e.WebErrorStatus); }
            };
            web.Source = new Uri("https://chatgpt.com/");
        }
        catch (Exception ex)
        {
            lastErrorDetail = DateTimeOffset.Now.ToString("O") + Environment.NewLine + ex;
            SetStatus("WebView2 初始化失败：" + ex.Message);
            MessageBox.Show(this, "需要 Microsoft Edge WebView2 Runtime。\n" + ex.Message, "初始化失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void OnMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            var m = JsonNode.Parse(e.WebMessageAsJson) as JsonObject;
            string? messageKind = m?["kind"]?.GetValue<string>();
            if (messageKind == "observer-ready")
            {
                AppendLog("ChatGPT 助手代码块监听器已启动" +
                    (m?["detail"]?.GetValue<string>() is string detail ? "（" + detail + "）" : ""));
                return;
            }
            if (messageKind == "observer-status")
            {
                int blocks = m?["assistantBlocks"]?.GetValue<int>() ?? 0;
                int scans = m?["scanCount"]?.GetValue<int>() ?? 0;
                AppendLog($"监听扫描：助手代码块 {blocks} 个（累计扫描 {scans} 次）");
                return;
            }
            if (messageKind == "observer-captured")
            {
                string id = m?["taskId"]?.GetValue<string>() ?? "unknown";
                string type = m?["type"]?.GetValue<string>() ?? "unknown";
                AppendLog($"网页监听器捕获任务：{type} / {id}");
                return;
            }
            if (messageKind == "observer-error")
            {
                string error = m?["message"]?.GetValue<string>() ?? "未知错误";
                lastErrorDetail = DateTimeOffset.Now.ToString("O") + Environment.NewLine + "网页监听器错误：" + error;
                AppendLog("网页监听器错误：" + error);
                SetStatus("网页监听器异常：" + error);
                return;
            }
            if (messageKind != "local-agent-task" || m?["task"] is not JsonObject t) return;
            if (t["protocol"]?.GetValue<string>() != "gpt-local-agent" || t["version"]?.GetValue<int>() != 1)
            {
                SetStatus("任务协议不匹配：需要 gpt-local-agent v1");
                AppendLog("拒绝协议不匹配的任务");
                return;
            }
            string taskId = t["task_id"]?.GetValue<string>() ?? "";
            if (!Guid.TryParse(taskId, out Guid parsedTaskId))
            {
                SetStatus("任务编号无效或重复，已拒绝");
                AppendLog("拒绝无效任务编号：" + taskId);
                return;
            }
            taskId = parsedTaskId.ToString("D");
            t["task_id"] = taskId;
            if (taskStates.Contains(taskId) || !receivedTaskIds.Add(taskId))
            {
                SetStatus("任务编号无效或重复，已拒绝");
                AppendLog("拒绝重复任务编号：" + taskId);
                return;
            }
            var captured = (JsonObject)t.DeepClone();
            string taskType = captured["type"]?.GetValue<string>() ?? "unknown";
            if (taskType == "auto_click") ApplyAutoClickOptions(captured);
            if (pending is null && !isExecuting && queuedTasks.Count == 0)
            {
                pending = captured;
                lastTaskId = taskId;
                RecordTaskState(taskId, "RECEIVED", taskType);
                ShowPendingTask("●  已捕获新任务");
                UpdateExecutionControls();
            }
            else if (queuedTasks.Count >= 100)
            {
                receivedTaskIds.Remove(taskId);
                SetStatus("任务队列已满（最多 100 项），已拒绝新任务");
                AppendLog("队列已满，拒绝任务：" + taskId);
                return;
            }
            else
            {
                queuedTasks.Enqueue(captured);
                RecordTaskState(taskId, "QUEUED", taskType);
                AppendLog("任务已进入队列 " + taskId + "（等待数：" + queuedTasks.Count + "）");
                UpdateExecutionControls();
            }
            sendBack.Enabled = false;
            if (!consoleVisible) ToggleConsole();
            AppendLog("接收任务 " + taskId + "：" + (captured["type"]?.GetValue<string>() ?? "unknown"));
            SetStatus(queuedTasks.Count > 0 ? "任务已接收并排队" : "已捕获 ChatGPT 本地任务");
            ScheduleAutoRun();
        }
        catch (Exception ex) { lastErrorDetail = DateTimeOffset.Now.ToString("O") + Environment.NewLine + ex; SetStatus("任务解析失败：" + ex.Message); }
    }

    private Task StartExecution()
    {
        if (isExecuting) return activeExecutionTask ?? Task.CompletedTask;
        activeExecutionTask = ExecutePending();
        return activeExecutionTask;
    }

    private async Task ExecutePending()
    {
        if (pending is null || isExecuting || queuePaused) return;
        JsonObject executingTask = (JsonObject)pending.DeepClone();
        isExecuting = true;
        activeTaskCancellation = new CancellationTokenSource();
        run.Enabled = false;
        string executingTaskId = executingTask["task_id"]?.GetValue<string>() ?? "unknown";
        string executingTaskType = executingTask["type"]?.GetValue<string>() ?? "unknown";
        if (!RecordTaskState(executingTaskId, "RUNNING", executingTaskType))
        {
            activeTaskCancellation.Dispose();
            activeTaskCancellation = null;
            isExecuting = false;
            taskState.Text = "⚠  任务状态无法保存，已暂停";
            UpdateExecutionControls();
            return;
        }
        taskState.Text = "◌  正在执行";
        taskState.ForeColor = Accent;
        AppendLog("开始执行本地任务：" + executingTaskId);
        SetStatus("正在执行…");
        UpdateExecutionControls();
        try
        {
            AppendLog("任务动作：" + DescribeTaskAction(executingTask));
            lastResult = await agent.RunAsync(
                executingTask,
                msg => MessageBox.Show(this, msg, "本地操作确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes,
                activeTaskCancellation.Token,
                WaitIfQueueResumedAsync);
            lastResultTaskId = executingTaskId;
            resultBox.Text = lastResult;
            sendBack.Enabled = true;
            bool resultCancelled = IsTaskResultCancelled(lastResult);
            bool resultOk = IsTaskResultSuccessful(lastResult);
            taskState.Text = resultCancelled ? "■  自动点击已停止" :
                resultOk ? "✓  任务已完成" : "⚠  任务执行未通过";
            taskState.ForeColor = resultOk
                ? Color.FromArgb(116, 205, 157)
                : Color.FromArgb(238, 180, 100);
            RecordTaskState(executingTaskId,
                resultCancelled ? "CANCELLED" : resultOk ? "SUCCEEDED" : "FAILED",
                executingTaskType);
            AppendLog((resultCancelled ? "自动点击已停止" : resultOk ? "任务执行完成" : "任务执行未通过") +
                "，结果摘要：" + SummarizeTaskResult(lastResult));
            SetStatus(resultCancelled ? "自动点击已停止 · 正在回传执行结果" :
                resultOk ? "执行完成 · 正在自动回传 ChatGPT" : "任务返回失败状态 · 正在回传结果");
            await ReturnResult(true);
        }
        catch (OperationCanceledException)
        {
            RecordTaskState(executingTaskId, "CANCELLED", executingTaskType);
            lastResult = JsonSerializer.Serialize(new { ok = false, code = "CANCELLED", message = "任务已被急停取消。" });
            lastResultTaskId = executingTaskId;
            resultBox.Text = lastResult;
            sendBack.Enabled = true;
            taskState.Text = "■  任务已取消";
            taskState.ForeColor = Color.FromArgb(238, 180, 100);
            AppendLog("任务已取消：" + executingTaskId);
            SetStatus("任务已急停取消 · 正在回传取消结果");
            await ReturnResult(true);
        }
        catch (Exception ex)
        {
            RecordTaskState(executingTaskId, "FAILED", executingTaskType);
            lastResult = JsonSerializer.Serialize(new { ok = false, code = "EXECUTION_FAILED", message = ex.Message });
            lastResultTaskId = executingTaskId;
            resultBox.Text = lastResult;
            sendBack.Enabled = true;
            taskState.Text = "✕  执行失败";
            taskState.ForeColor = Color.FromArgb(238, 126, 126);
            AppendLog("执行失败：" + ex.Message);
            SetStatus("执行失败 · 正在回传错误");
            await ReturnResult(true);
        }
        finally
        {
            activeTaskCancellation?.Dispose();
            activeTaskCancellation = null;
            isExecuting = false;
            pending = null;
            if (!queuePaused && queuedTasks.Count > 0)
            {
                pending = queuedTasks.Dequeue();
                lastTaskId = pending["task_id"]?.GetValue<string>();
                ShowPendingTask("◷  队列任务待执行");
                sendBack.Enabled = false;
                AppendLog("已切换到下一项排队任务：" + lastTaskId);
            }
            else if (queuePaused)
            {
                taskState.Text = "Ⅱ  队列已暂停";
                AppendLog("当前任务结束，后续任务保持暂停");
            }
            else if (queuedTasks.Count == 0)
            {
                run.Enabled = false;
            }
            UpdateExecutionControls();
            ScheduleAutoRun();
        }
    }

    private async Task CloseWhenExecutionStopsAsync()
    {
        try
        {
            if (activeExecutionTask is not null) await activeExecutionTask;
        }
        catch { }
        if (!IsDisposed)
        {
            Close();
        }
    }

    private static TaskCompletionSource<bool> CreateCompletedQueueSignal()
    {
        var signal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        signal.SetResult(true);
        return signal;
    }

    private void SetQueuePaused(bool paused)
    {
        if (paused == queuePaused) return;
        if (paused)
        {
            queueResumeSignal = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            queuePaused = true;
        }
        else
        {
            queuePaused = false;
            queueResumeSignal.TrySetResult(true);
        }
    }

    private async Task WaitIfQueueResumedAsync(CancellationToken cancellationToken)
    {
        while (queuePaused)
        {
            cancellationToken.ThrowIfCancellationRequested();
            TaskCompletionSource<bool> signal = queueResumeSignal;
            await signal.Task.WaitAsync(cancellationToken);
        }
    }

    private void ApplyAutoClickOptions(JsonObject task)
    {
        int[] intervals = { 500, 1000, 5000, 10000 };
        string[] modes = { "left", "right", "double" };
        int[] counts = { 10, 100, 0 };
        int intervalIndex = Math.Clamp(clickInterval.SelectedIndex, 0, intervals.Length - 1);
        int modeIndex = Math.Clamp(clickMode.SelectedIndex, 0, modes.Length - 1);
        int countIndex = Math.Clamp(clickCount.SelectedIndex, 0, counts.Length - 1);
        task["interval_ms"] = intervals[intervalIndex];
        task["click_mode"] = modes[modeIndex];
        task["count"] = counts[countIndex];
        string countLabel = counts[countIndex] == 0 ? "持续（急停可结束）" : counts[countIndex] + " 次";
        AppendLog($"自动点击选项：{modes[modeIndex]}，间隔 {intervals[intervalIndex]}ms，次数 {countLabel}；采用本地界面设置");
    }

    private static bool IsTaskResultCancelled(string? result)
    {
        if (string.IsNullOrWhiteSpace(result)) return false;
        try
        {
            var node = JsonNode.Parse(result) as JsonObject;
            return node?["code"]?.GetValue<string>() == "CANCELLED";
        }
        catch { return false; }
    }

    private void ToggleQueuePause()
    {
        SetQueuePaused(!queuePaused);
        if (!queuePaused && pending is null && queuedTasks.Count > 0)
        {
            pending = queuedTasks.Dequeue();
            lastTaskId = pending["task_id"]?.GetValue<string>();
            ShowPendingTask("◷  队列任务待执行");
        }
        pauseQueue.Text = queuePaused ? "▶  继续队列" : "Ⅱ  暂停队列";
        AppendLog(queuePaused ? "队列已暂停；自动点击会在下一次点击前暂停，其他原子操作安全结束" : "队列已继续");
        if (isExecuting && pending?["type"]?.GetValue<string>() == "auto_click")
            taskState.Text = queuePaused ? "Ⅱ  自动点击已暂停" : "◌  自动点击运行中";
        SetStatus(queuePaused ? "队列暂停中" : "队列已恢复");
        UpdateExecutionControls();
        if (!queuePaused) ScheduleAutoRun();
    }

    private void ToggleAutoRun()
    {
        autoRunEnabled = !autoRunEnabled;
        autoRunToggle.Text = autoRunEnabled ? "自动运行：开" : "自动运行：关";
        autoRunToggle.BackColor = autoRunEnabled ? Color.FromArgb(56, 104, 166) : Raised;
        AppendLog(autoRunEnabled ? "自动运行模式已开启" : "自动运行模式已关闭；保留手动执行");
        SetStatus(autoRunEnabled ? "自动运行已开启" : "自动运行已关闭");
        if (autoRunEnabled) ScheduleAutoRun();
    }

    private void ScheduleAutoRun()
    {
        if (!autoRunEnabled || queuePaused || isExecuting || closingRequested || pending is null || autoRunScheduled || IsDisposed)
            return;
        autoRunScheduled = true;
        BeginInvoke(new Action(async () =>
        {
            autoRunScheduled = false;
            if (autoRunEnabled && !queuePaused && !isExecuting && !closingRequested && pending is not null)
                await StartExecution();
        }));
    }

    private void EmergencyStop()
    {
        int discarded = queuedTasks.Count;
        var cancelledTasks = new List<(string TaskId, string State, string Type)>();
        if (pending is not null)
            cancelledTasks.Add((
                pending["task_id"]?.GetValue<string>() ?? "unknown",
                "CANCELLED",
                pending["type"]?.GetValue<string>() ?? "unknown"));
        foreach (var queued in queuedTasks)
            cancelledTasks.Add((
                queued["task_id"]?.GetValue<string>() ?? "unknown",
                "CANCELLED",
                queued["type"]?.GetValue<string>() ?? "unknown"));
        if (cancelledTasks.Count > 0) RecordTaskStates(cancelledTasks);
        queuedTasks.Clear();
        pending = null;
        SetQueuePaused(true);
        activeTaskCancellation?.Cancel();
        taskBox.Clear();
        pauseQueue.Text = "▶  继续队列";
        taskState.Text = isExecuting ? "■  正在取消当前任务…" : "■  已急停";
        taskState.ForeColor = Color.FromArgb(238, 126, 126);
        AppendLog($"急停：已清空 {discarded} 项排队任务，并请求取消当前任务");
        SetStatus("急停已触发；当前操作正在取消");
        UpdateExecutionControls();
    }

    private bool RecordTaskStates(IEnumerable<(string TaskId, string State, string Type)> updates)
    {
        try
        {
            taskStates.SetStates(updates);
            return true;
        }
        catch (Exception ex)
        {
            SetQueuePaused(true);
            pauseQueue.Text = "▶  继续队列";
            AppendLog("任务状态保存失败，自动队列已暂停：" + ex.Message);
            SetStatus("任务状态无法持久化，已暂停自动执行");
            return false;
        }
    }

    private bool RecordTaskState(string taskId, string state, string type)
    {
        try
        {
            taskStates.SetState(taskId, state, type);
            return true;
        }
        catch (Exception ex)
        {
            SetQueuePaused(true);
            pauseQueue.Text = "▶  继续队列";
            AppendLog("任务状态保存失败，自动队列已暂停：" + ex.Message);
            SetStatus("任务状态无法持久化，已暂停自动执行");
            return false;
        }
    }

    private void UpdateExecutionControls()
    {
        run.Enabled = pending is not null && !isExecuting && !queuePaused;
        pauseQueue.Enabled = queuePaused || isExecuting || pending is not null || queuedTasks.Count > 0;
        emergencyStop.Enabled = isExecuting || pending is not null || queuedTasks.Count > 0;
    }

    private static string DescribeTaskAction(JsonObject task)
    {
        string type = task["type"]?.GetValue<string>() ?? "unknown";
        if (type is "click" or "double_click")
            return $"{type}; window={task["window_title"]?.GetValue<string>()}; x={task["x"]}; y={task["y"]}; button={task["button"] ?? "left"}";
        if (type == "type_text")
            return $"type_text; window={task["window_title"]?.GetValue<string>()}; characters={(task["text"]?.GetValue<string>() ?? "").Length}";
        if (type == "press_key_combo")
            return $"press_key_combo; window={task["window_title"]?.GetValue<string>()}; keys={task["keys"]}";
        if (type == "activate_window")
            return $"activate_window; window={task["window_title"]?.GetValue<string>()}";
        if (type == "auto_click")
            return $"auto_click; window={task["window_title"]}; x={task["x"]}; y={task["y"]}; mode={task["click_mode"]}; interval_ms={task["interval_ms"]}; count={task["count"]}";
        if (type == "move_mouse")
            return $"move_mouse; window={task["window_title"]}; x={task["x"]}; y={task["y"]}";
        if (type == "scroll")
            return $"scroll; window={task["window_title"]}; x={task["x"]}; y={task["y"]}; delta={task["delta"]}";
        if (type == "drag")
            return $"drag; window={task["window_title"]}; from=({task["from_x"]},{task["from_y"]}); to=({task["to_x"]},{task["to_y"]})";
        if (type is "write_file" or "read_file" or "list_directory")
            return $"{type}; path={task["path"]}";
        return type;
    }

    private static bool IsTaskResultSuccessful(string? result)
    {
        if (string.IsNullOrWhiteSpace(result)) return false;
        try
        {
            var node = JsonNode.Parse(result) as JsonObject;
            return node?["ok"]?.GetValue<bool>() == true;
        }
        catch
        {
            return false;
        }
    }

    private static string SummarizeTaskResult(string? result)
    {
        if (string.IsNullOrWhiteSpace(result)) return "无返回内容";
        try
        {
            var node = JsonNode.Parse(result) as JsonObject;
            if (node is not null)
            {
                string state = node["ok"]?.GetValue<bool>() == true ? "成功" :
                    node["ok"]?.GetValue<bool>() == false ? "未成功" : "已返回";
                string detail = node["result"]?.GetValue<string>() ??
                    node["message"]?.GetValue<string>() ??
                    node["code"]?.GetValue<string>() ?? "";
                if (node["cycles_completed"] is JsonValue cyclesNode &&
                    cyclesNode.TryGetValue<long>(out long cycles) &&
                    node["total_clicks"] is JsonValue clicksNode &&
                    clicksNode.TryGetValue<long>(out long clicks))
                    detail = $"已完成 {cycles} 轮、实际点击 {clicks} 次。" + detail;
                if (detail.Length > 180) detail = detail[..180] + "…";
                return state + (detail.Length == 0 ? "" : "：" + detail);
            }
        }
        catch { }
        return result.Length > 180 ? result[..180] + "…" : result;
    }

    private void ShowPendingTask(string label)
    {
        if (pending is null) return;
        taskBox.Text = pending.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        taskState.Text = label + (queuedTasks.Count > 0 ? $" · 后续排队 {queuedTasks.Count} 项" : "");
        taskState.ForeColor = Accent;
    }

    private async Task ReturnResult(bool send)
    {
        if (closingRequested || string.IsNullOrWhiteSpace(lastResult) || web.CoreWebView2 is null) return;
        string payload = "本地小助手执行结果（任务编号：" + (lastResultTaskId ?? "unknown") + "）：\n" + lastResult;
        sendBack.Enabled = false;
        try
        {
            string json = JsonSerializer.Serialize(payload);
            string fillScript = @"(()=>{const text=" + json + @";const ed=Array.from(document.querySelectorAll('[contenteditable=""true""][role=""textbox""],textarea')).find(x=>x.getClientRects().length&&!x.disabled);if(!ed)return 'NO_EDITOR';const current=ed.tagName==='TEXTAREA'?ed.value:(ed.innerText||ed.textContent||'');const marker='本地小助手执行结果（任务编号：'+(" + JsonSerializer.Serialize(lastResultTaskId ?? "unknown") + ")+'）';if(current.trim()&&!current.includes(marker))return 'EDITOR_NOT_EMPTY';ed.focus();if(!current.trim()&&ed.tagName==='TEXTAREA'){Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype,'value').set.call(ed,text);ed.dispatchEvent(new Event('input',{bubbles:true}));}else if(!current.trim()){document.execCommand('insertText',false,text);ed.dispatchEvent(new InputEvent('input',{bubbles:true,inputType:'insertText',data:text}));}return 'FILLED';})();";
            string fillOutcome = await web.CoreWebView2.ExecuteScriptAsync(fillScript);
            if (fillOutcome.Contains("NO_EDITOR"))
            {
                Clipboard.SetText(payload);
                sendBack.Enabled = true;
                SetStatus("找不到 ChatGPT 输入框，结果已复制到剪贴板");
                AppendLog("回传未发送：找不到输入框，结果已复制");
                return;
            }
            if (fillOutcome.Contains("EDITOR_NOT_EMPTY"))
            {
                sendBack.Enabled = true;
                SetStatus("ChatGPT 输入框已有草稿，为避免覆盖，结果未自动发送");
                AppendLog("回传暂停：输入框已有内容，未覆盖用户草稿");
                return;
            }

            if (!send)
            {
                sendBack.Enabled = true;
                SetStatus("结果已填入 ChatGPT 输入框");
                return;
            }

            await Task.Delay(250);
            string clickOutcome = "";
            int beforeCount = -1;
            for (int attempt = 0; attempt < 40; attempt++)
            {
                if (closingRequested) return;
                string clickScript = @"(()=>{const stop=Array.from(document.querySelectorAll('button')).some(x=>x.getClientRects().length&&(x.getAttribute('data-testid')==='stop-button'||/stop generating|停止生成/i.test(x.getAttribute('aria-label')||'')));if(stop)return 'BUSY';const b=Array.from(document.querySelectorAll('button')).find(x=>x.getClientRects().length&&(x.getAttribute('data-testid')==='send-button'||/send message|发送消息/i.test(x.getAttribute('aria-label')||'')));if(!b||b.disabled)return 'NOT_READY';const n=document.querySelectorAll('[data-message-author-role=""user""]').length;b.click();return 'CLICKED:'+n;})();";
                string raw = await web.CoreWebView2.ExecuteScriptAsync(clickScript);
                clickOutcome = JsonSerializer.Deserialize<string>(raw) ?? "";
                if (clickOutcome.StartsWith("CLICKED:", StringComparison.Ordinal))
                {
                    if (int.TryParse(clickOutcome["CLICKED:".Length..], out int parsedBefore))
                        beforeCount = parsedBefore;
                    break;
                }
                await Task.Delay(500);
            }

            if (beforeCount < 0)
            {
                sendBack.Enabled = true;
                SetStatus("结果已填入，但 ChatGPT 尚未就绪，未确认发送");
                AppendLog("回传等待超时：未找到可用发送按钮，结果保留在输入框");
                return;
            }

            await Task.Delay(1500);
            if (closingRequested) return;
            string verifyScript = @"(()=>{const n=document.querySelectorAll('[data-message-author-role=""user""]').length;const ed=Array.from(document.querySelectorAll('[contenteditable=""true""][role=""textbox""],textarea')).find(x=>x.getClientRects().length&&!x.disabled);const value=ed?(ed.tagName==='TEXTAREA'?ed.value:(ed.innerText||ed.textContent||'')):null;return n+'|'+(ed&&value.trim().length===0?'1':'0');})();";
            string verifyRaw = await web.CoreWebView2.ExecuteScriptAsync(verifyScript);
            string verify = JsonSerializer.Deserialize<string>(verifyRaw) ?? "";
            string[] parts = verify.Split('|');
            int afterCount = parts.Length > 0 && int.TryParse(parts[0], out int parsedCount) ? parsedCount : beforeCount;
            bool composerCleared = parts.Length > 1 && parts[1] == "1";
            if (afterCount > beforeCount || composerCleared)
            {
                sendBack.Enabled = false;
                SetStatus("执行结果已发送并确认");
                AppendLog("执行结果已发送到 ChatGPT，并检测到发送完成");
            }
            else
            {
                sendBack.Enabled = true;
                SetStatus("发送状态无法确认，结果仍保留在输入框");
                AppendLog("执行结果发送未确认；保留手动重试入口");
            }
        }
        catch (Exception ex)
        {
            sendBack.Enabled = true;
            SetStatus("回传失败：" + ex.Message);
            AppendLog("回传失败：" + ex.Message);
        }
    }

    private void AppendLog(string message)
    {
        try
        {
            persistentLog.Append(message, IsCriticalLog(message));
        }
        catch (Exception ex)
        {
            status.Text = "日志写入失败！请检查 D 盘空间/权限：" + ex.Message;
        }

        string line = $"[{DateTime.Now:HH:mm:ss.fff}]  {message}";
        if (logBox.TextLength > 100000) logBox.Text = logBox.Text[^75000..];
        logBox.AppendText((logBox.TextLength == 0 ? "" : Environment.NewLine) + line);
    }

    private static bool IsCriticalLog(string message)
    {
        string[] critical = { "程序启动", "接收任务", "开始执行", "执行完成", "执行失败", "写入", "覆盖", "备份", "暂停", "继续", "停止", "急停", "拒绝", "日志写入失败", "工作目录已切换", "结果已回传" };
        return critical.Any(k => message.Contains(k, StringComparison.OrdinalIgnoreCase));
    }

    private void SetStatus(string message) => status.Text = message;

    private static TextBox MakeOutputBox() => new()
    {
        Multiline = true, Dock = DockStyle.Fill, ReadOnly = true,
        ScrollBars = ScrollBars.Both, WordWrap = false,
        BackColor = Color.FromArgb(13, 24, 41), ForeColor = Color.FromArgb(218, 229, 244),
        BorderStyle = BorderStyle.None, Font = new Font("Consolas", 9)
    };

    private static void StyleOutput(TextBox box)
    {
        box.BackColor = Color.FromArgb(13, 24, 41);
        box.ForeColor = Color.FromArgb(218, 229, 244);
        box.BorderStyle = BorderStyle.None;
    }

    private static Label MakeLabel(string text, Color color, float size = 9, bool bold = false) => new()
    {
        Text = text, AutoSize = false, Dock = DockStyle.Fill, ForeColor = color,
        Font = new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular),
        TextAlign = ContentAlignment.MiddleLeft
    };

    private static ComboBox MakeOptionCombo() => new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList,
        FlatStyle = FlatStyle.Flat,
        BackColor = Raised,
        ForeColor = Color.White,
        Font = new Font("Segoe UI", 8, FontStyle.Regular),
        Height = 28,
        Margin = new Padding(2, 0, 2, 0)
    };

    private static Button MakeButton(string text, bool primary = false)
    {
        var button = new Button
        {
            Text = text, Height = 34, AutoSize = false, FlatStyle = FlatStyle.Flat,
            BackColor = primary ? Color.FromArgb(39, 119, 215) : Color.FromArgb(38, 58, 86),
            ForeColor = Color.FromArgb(247, 250, 255), Font = new Font("Segoe UI", 9, FontStyle.Bold),
            Padding = new Padding(13, 4, 13, 4),
            FlatAppearance = { BorderSize = 0 },
            UseVisualStyleBackColor = false,
            Cursor = Cursors.Hand
        };
        button.FlatAppearance.BorderColor = button.BackColor;
        button.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(57, 139, 231) : Color.FromArgb(48, 70, 101);
        button.FlatAppearance.MouseDownBackColor = primary ? Color.FromArgb(29, 94, 170) : Color.FromArgb(27, 43, 65);
        ApplyRounded(button, 5);
        return button;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int valueSize);

    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwcpRound = 2;

    // Keep the existing GPT artwork, but apply a transparent rounded mask
    // to the title-bar/taskbar icon at runtime.
    private static System.Drawing.Icon CreateRoundedIcon(System.Drawing.Icon source, int radius)
    {
        // Render the alpha mask at 4x resolution, then let Windows scale the
        // icon down. This avoids the visibly jagged edge of a 64px clip mask.
        const int size = 256;
        using var sourceBitmap = source.ToBitmap();
        using var bitmap = new Bitmap(size, size, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.Clear(Color.Transparent);
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.CompositingQuality = CompositingQuality.HighQuality;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;

            using var path = new GraphicsPath();
            int scaledRadius = radius * 4;
            int diameter = scaledRadius * 2;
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

    private const int DwmwcpDoNotRound = 1;

    private static void ApplyRounded(Control control, int radius)
    {
        void UpdateRegion()
        {
            if (control.Width < 2 || control.Height < 2) return;

            bool maximized = control is Form form &&
                form.WindowState == FormWindowState.Maximized;
            int effectiveRadius = maximized ? 0 : radius;
            var previous = control.Region;

            // Use DWM's compositor-rounded corners for the top-level window.
            // Explicitly switch to square corners when maximized; this avoids
            // carrying the normal-window corner preference across state changes.
            if (control is Form nativeForm && nativeForm.IsHandleCreated)
            {
                int preference = maximized ? DwmwcpDoNotRound : DwmwcpRound;
                try
                {
                    if (DwmSetWindowAttribute(nativeForm.Handle, DwmwaWindowCornerPreference,
                            ref preference, sizeof(int)) == 0)
                    {
                        nativeForm.Region = null;
                        previous?.Dispose();
                        return;
                    }
                }
                catch (DllNotFoundException) { }
                catch (EntryPointNotFoundException) { }
            }

            // Older Windows versions do not expose DWM corner preferences.
            // Retain the existing rounded Region fallback only in normal state.
            if (effectiveRadius == 0)
            {
                control.Region = null;
                previous?.Dispose();
                return;
            }

            int d = Math.Min(effectiveRadius * 2, Math.Min(control.Width, control.Height));
            using var path = new GraphicsPath();
            path.AddArc(0, 0, d, d, 180, 90);
            path.AddArc(control.Width - d, 0, d, d, 270, 90);
            path.AddArc(control.Width - d, control.Height - d, d, d, 0, 90);
            path.AddArc(0, control.Height - d, d, d, 90, 90);
            path.CloseFigure();
            var next = new Region(path);
            control.Region = next;
            previous?.Dispose();
        }

        // Keep one update path for size/state changes and handle recreation.
        control.Resize += (_, _) => UpdateRegion();
        control.HandleCreated += (_, _) => UpdateRegion();
        UpdateRegion();
    }
}
