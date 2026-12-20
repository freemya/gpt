using System.Diagnostics;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;

namespace GptLocal.Desktop;

internal static class WindowsControl
{
    private delegate bool EnumWindowsProc(nint hWnd, nint lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc callback, nint lParam);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint hWnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hWnd, StringBuilder text, int count);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hWnd, out uint processId);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hWnd);
    [DllImport("user32.dll")] private static extern bool ShowWindow(nint hWnd, int command);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, nuint extraInfo);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    private const uint MouseLeftDown = 0x0002, MouseLeftUp = 0x0004;
    private const uint MouseRightDown = 0x0008, MouseRightUp = 0x0010;
    private const uint InputKeyboard = 1, KeyUp = 0x0002, Unicode = 0x0004;
    private const int SwRestore = 9;

    [StructLayout(LayoutKind.Sequential)]
    private struct INPUT { public uint type; public InputUnion data; }
    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion { [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nuint dwExtraInfo; }

    public static string ListWindows()
    {
        var rows = new List<string>();
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd)) return true;
            var title = new StringBuilder(512);
            GetWindowText(hWnd, title, title.Capacity);
            if (string.IsNullOrWhiteSpace(title.ToString())) return true;
            GetWindowThreadProcessId(hWnd, out var pid);
            rows.Add($"标题={title}; PID={pid}; HWND=0x{hWnd.ToInt64():X}");
            return true;
        }, 0);
        return rows.Count == 0 ? "没有找到可见窗口。" : string.Join(Environment.NewLine, rows);
    }

    public static string ActivateWindow(string titlePart)
    {
        if (string.IsNullOrWhiteSpace(titlePart)) return "窗口标题不能为空。";
        nint found = 0;
        string foundTitle = "";
        EnumWindows((hWnd, _) =>
        {
            if (!IsWindowVisible(hWnd)) return true;
            var title = new StringBuilder(512);
            GetWindowText(hWnd, title, title.Capacity);
            if (title.ToString().Contains(titlePart, StringComparison.OrdinalIgnoreCase))
            {
                found = hWnd;
                foundTitle = title.ToString();
                return false;
            }
            return true;
        }, 0);
        if (found == 0) return $"没有找到标题包含“{titlePart}”的窗口。";
        ShowWindow(found, SwRestore);
        return SetForegroundWindow(found) ? $"已切换到窗口：{foundTitle}" : $"找到了窗口“{foundTitle}”，但 Windows 未允许切换前台。";
    }

    public static string LaunchApp(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return "程序路径不能为空。";
        if (fileName.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return "程序路径包含无效字符。";
        Process.Start(new ProcessStartInfo { FileName = fileName, UseShellExecute = true });
        return $"已请求 Windows 启动：{fileName}";
    }

    public static string Click(int x, int y, string button)
    {
        var bounds = SystemInformation.VirtualScreen;
        if (x < bounds.Left || y < bounds.Top || x >= bounds.Right || y >= bounds.Bottom)
            return $"坐标超出屏幕范围：{bounds}.";
        if (!SetCursorPos(x, y)) return "移动鼠标失败。";
        var (down, up) = button.Equals("right", StringComparison.OrdinalIgnoreCase)
            ? (MouseRightDown, MouseRightUp) : (MouseLeftDown, MouseLeftUp);
        mouse_event(down, 0, 0, 0, 0);
        mouse_event(up, 0, 0, 0, 0);
        return $"已执行{(down == MouseRightDown ? "右键" : "左键")}点击 ({x}, {y})。";
    }

    public static string TypeText(string text)
    {
        if (text.Length > 4000) return "单次输入最多 4000 个字符。";
        foreach (var ch in text)
        {
            var inputs = new[]
            {
                new INPUT { type = InputKeyboard, data = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = Unicode } } },
                new INPUT { type = InputKeyboard, data = new InputUnion { ki = new KEYBDINPUT { wScan = ch, dwFlags = Unicode | KeyUp } } }
            };
            if (SendInput(2, inputs, Marshal.SizeOf<INPUT>()) != 2) return "键盘输入中断。";
        }
        return $"已输入 {text.Length} 个字符。";
    }

    public static string PressKey(string key)
    {
        var keys = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            ["ENTER"] = 0x0D, ["TAB"] = 0x09, ["ESC"] = 0x1B, ["ESCAPE"] = 0x1B,
            ["SPACE"] = 0x20, ["BACKSPACE"] = 0x08, ["DELETE"] = 0x2E,
            ["UP"] = 0x26, ["DOWN"] = 0x28, ["LEFT"] = 0x25, ["RIGHT"] = 0x27,
            ["CTRL"] = 0x11, ["ALT"] = 0x12, ["SHIFT"] = 0x10,
            ["F1"] = 0x70, ["F2"] = 0x71, ["F3"] = 0x72, ["F4"] = 0x73,
            ["F5"] = 0x74, ["F6"] = 0x75, ["F7"] = 0x76, ["F8"] = 0x77,
            ["F9"] = 0x78, ["F10"] = 0x79, ["F11"] = 0x7A, ["F12"] = 0x7B
        };
        if (!keys.TryGetValue(key, out var vk)) return "不支持该按键。支持 Enter/Tab/Esc/Space/方向键/Ctrl/Alt/Shift/F1-F12。";
        var inputs = new[]
        {
            new INPUT { type = InputKeyboard, data = new InputUnion { ki = new KEYBDINPUT { wVk = vk } } },
            new INPUT { type = InputKeyboard, data = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = KeyUp } } }
        };
        return SendInput(2, inputs, Marshal.SizeOf<INPUT>()) == 2 ? $"已按下 {key}。" : "按键发送失败。";
    }

    public static string CaptureScreen()
    {
        var bounds = SystemInformation.VirtualScreen;
        var folder = Path.Combine(AppContext.BaseDirectory, "Screenshots");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"screen_{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");
        using var bitmap = new Bitmap(bounds.Width, bounds.Height);
        using (var graphics = Graphics.FromImage(bitmap))
            graphics.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
        bitmap.Save(path, ImageFormat.Png);
        return $"屏幕截图已保存：{path}；尺寸 {bounds.Width}x{bounds.Height}。";
    }

    public static string ListProcesses()
    {
        var rows = Process.GetProcesses().OrderBy(p => SafeName(p))
            .Select(p => $"{p.Id}\t{SafeName(p)}");
        return string.Join(Environment.NewLine, rows);
    }

    private static string SafeName(Process process)
    {
        try { return process.ProcessName; } catch { return "(不可读取)"; }
    }
}
