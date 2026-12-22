using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace GptLocal.Desktop;

internal static class DesktopAutomationTools
{
    private const uint MouseLeftDown = 0x0002, MouseLeftUp = 0x0004;
    private const uint MouseRightDown = 0x0008, MouseRightUp = 0x0010;
    private const uint MouseWheel = 0x0800;
    private const uint InputKeyboard = 1, KeyUp = 0x0002;
    private const int MaxTextBytes = 1024 * 1024;

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, nuint extraInfo);
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetWindowText(nint hWnd, StringBuilder text, int count);
    [DllImport("user32.dll", SetLastError = true)] private static extern uint SendInput(uint count, INPUT[] inputs, int size);

    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public uint type; public InputUnion data; }
    [StructLayout(LayoutKind.Explicit)] private struct InputUnion { [FieldOffset(0)] public KEYBDINPUT ki; }
    [StructLayout(LayoutKind.Sequential)] private struct KEYBDINPUT { public ushort wVk, wScan; public uint dwFlags, time; public nuint dwExtraInfo; }

    public static string DesktopInfo()
    {
        var screen = SystemInformation.VirtualScreen;
        var cursor = Cursor.Position;
        var title = new StringBuilder(512);
        GetWindowText(GetForegroundWindow(), title, title.Capacity);
        return $"桌面分辨率范围：左={screen.Left}, 上={screen.Top}, 宽={screen.Width}, 高={screen.Height}；鼠标位置：({cursor.X},{cursor.Y})；当前前台窗口：{(title.Length == 0 ? "(无标题)" : title.ToString())}";
    }

    public static string MoveMouse(int x, int y)
    {
        if (!InsideScreen(x, y)) return "坐标超出屏幕范围。";
        return SetCursorPos(x, y) ? $"鼠标已移动到 ({x},{y})。" : "鼠标移动失败。";
    }

    public static string Scroll(int x, int y, int delta)
    {
        if (!InsideScreen(x, y)) return "滚动坐标超出屏幕范围。";
        if (delta == 0 || Math.Abs((long)delta) > 2400) return "滚轮增量无效，允许范围为 -2400 到 2400。";
        if (!SetCursorPos(x, y)) return "鼠标定位失败。";
        mouse_event(MouseWheel, 0, 0, unchecked((uint)delta), 0);
        return $"已在 ({x},{y}) 滚动鼠标滚轮，增量 {delta}。";
    }

    public static string Drag(int fromX, int fromY, int toX, int toY, string button) =>
        Drag(fromX, fromY, toX, toY, button, CancellationToken.None);

    public static string Drag(int fromX, int fromY, int toX, int toY, string button, CancellationToken cancellationToken)
    {
        if (!InsideScreen(fromX, fromY) || !InsideScreen(toX, toY)) return "拖拽坐标超出屏幕范围。";
        bool right = button.Equals("right", StringComparison.OrdinalIgnoreCase);
        uint down = right ? MouseRightDown : MouseLeftDown;
        uint up = right ? MouseRightUp : MouseLeftUp;
        cancellationToken.ThrowIfCancellationRequested();
        if (!SetCursorPos(fromX, fromY)) return "无法定位拖拽起点。";
        mouse_event(down, 0, 0, 0, 0);
        try
        {
            var steps = 12;
            for (var i = 1; i <= steps; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var x = fromX + (toX - fromX) * i / steps;
                var y = fromY + (toY - fromY) * i / steps;
                SetCursorPos(x, y);
                Thread.Sleep(12);
            }
        }
        finally { mouse_event(up, 0, 0, 0, 0); }
        return $"已完成{(right ? "右键" : "左键")}拖拽：({fromX},{fromY}) → ({toX},{toY})。";
    }

    public static string PressKeyCombo(string combo)
    {
        if (string.IsNullOrWhiteSpace(combo) || combo.Length > 80) return "快捷键组合无效。";
        var names = combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (names.Length is < 1 or > 5) return "快捷键组合最多允许 5 个按键。";
        var keys = new List<ushort>();
        foreach (var name in names)
        {
            if (!TryMapKey(name, out var vk)) return $"不支持的按键：{name}";
            keys.Add(vk);
        }
        var inputs = new List<INPUT>();
        foreach (var vk in keys) inputs.Add(new INPUT { type = InputKeyboard, data = new InputUnion { ki = new KEYBDINPUT { wVk = vk } } });
        foreach (var vk in keys.AsEnumerable().Reverse()) inputs.Add(new INPUT { type = InputKeyboard, data = new InputUnion { ki = new KEYBDINPUT { wVk = vk, dwFlags = KeyUp } } });
        return SendInput((uint)inputs.Count, inputs.ToArray(), Marshal.SizeOf<INPUT>()) == inputs.Count
            ? $"已发送快捷键：{string.Join("+", names)}。"
            : "快捷键发送失败。";
    }

    public static string ListDirectory(string path, bool recursive)
    {
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return "目录不存在或不可访问。";
        var rows = new List<string>();
        try
        {
            var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            foreach (var entry in Directory.EnumerateFileSystemEntries(path, "*", option))
            {
                try
                {
                    var info = Directory.Exists(entry) ? (FileSystemInfo)new DirectoryInfo(entry) : new FileInfo(entry);
                    rows.Add($"{(info is DirectoryInfo ? "[目录]" : "[文件]")} {info.FullName}" +
                             (info is FileInfo file ? $" ({file.Length} bytes)" : ""));
                }
                catch { rows.Add(entry); }
                if (rows.Count >= 300) break;
            }
            return rows.Count == 0 ? "目录为空。" : string.Join(Environment.NewLine, rows);
        }
        catch (Exception ex) { return "读取目录失败：" + ex.Message; }
    }

    public static string ReadTextFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return "文件不存在或不可访问。";
        try
        {
            var info = new FileInfo(path);
            if (info.Length > MaxTextBytes) return $"文件超过 1 MB（当前 {info.Length} bytes），为避免一次读取过多内容，请先使用专门的分段读取功能。";
            var bytes = File.ReadAllBytes(path);
            if (bytes.Contains((byte)0)) return "该文件包含二进制数据，不按文本读取。";
            return new UTF8Encoding(false, true).GetString(bytes);
        }
        catch (Exception ex) { return "读取文件失败：" + ex.Message; }
    }

    public static string CreateDirectory(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "目录路径不能为空。";
        try { Directory.CreateDirectory(path); return "目录已确保存在：" + Path.GetFullPath(path); }
        catch (Exception ex) { return "创建目录失败：" + ex.Message; }
    }

    public static string WriteTextFile(string path, string content, bool overwrite)
    {
        if (string.IsNullOrWhiteSpace(path)) return "文件路径不能为空。";
        if (Encoding.UTF8.GetByteCount(content) > MaxTextBytes) return "单次写入最多 1 MB。";
        try
        {
            var full = Path.GetFullPath(path);
            var parent = Path.GetDirectoryName(full);
            if (parent is not null) Directory.CreateDirectory(parent);
            if (File.Exists(full))
            {
                if (!overwrite) return "目标文件已存在；如确实需要替换，请明确设置 overwrite=true。";
                var backup = full + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                File.Copy(full, backup, false);
                File.WriteAllText(full, content, new UTF8Encoding(false));
                return $"文件已更新：{full}；原文件备份：{backup}";
            }
            File.WriteAllText(full, content, new UTF8Encoding(false));
            return "文件已创建：" + full;
        }
        catch (Exception ex) { return "写入文件失败：" + ex.Message; }
    }

    public static string CopyFile(string source, string destination, bool overwrite)
    {
        if (!File.Exists(source)) return "源文件不存在。";
        try
        {
            var full = Path.GetFullPath(destination);
            var parent = Path.GetDirectoryName(full);
            if (parent is not null) Directory.CreateDirectory(parent);
            if (File.Exists(full) && !overwrite) return "目标文件已存在；未覆盖。";
            if (File.Exists(full))
            {
                var backup = full + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                File.Copy(full, backup, false);
            }
            File.Copy(source, full, overwrite);
            return $"文件已复制：{source} → {full}";
        }
        catch (Exception ex) { return "复制失败：" + ex.Message; }
    }

    public static string MoveFile(string source, string destination, bool overwrite)
    {
        if (!File.Exists(source)) return "源文件不存在。";
        try
        {
            var full = Path.GetFullPath(destination);
            var parent = Path.GetDirectoryName(full);
            if (parent is not null) Directory.CreateDirectory(parent);
            if (File.Exists(full))
            {
                if (!overwrite) return "目标文件已存在；未覆盖。";
                var backup = full + ".bak-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
                File.Copy(full, backup, false);
                File.Delete(full);
            }
            File.Move(source, full);
            return $"文件已移动：{source} → {full}";
        }
        catch (Exception ex) { return "移动失败：" + ex.Message; }
    }

    private static bool InsideScreen(int x, int y)
    {
        var b = SystemInformation.VirtualScreen;
        return x >= b.Left && y >= b.Top && x < b.Right && y < b.Bottom;
    }

    private static bool TryMapKey(string name, out ushort vk)
    {
        var key = name.ToUpperInvariant();
        if (key.Length == 1)
        {
            char c = key[0];
            if (c is >= 'A' and <= 'Z') { vk = (ushort)c; return true; }
            if (c is >= '0' and <= '9') { vk = (ushort)c; return true; }
        }
        var map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase)
        {
            ["CTRL"]=0x11,["CONTROL"]=0x11,["ALT"]=0x12,["SHIFT"]=0x10,["WIN"]=0x5B,
            ["ENTER"]=0x0D,["TAB"]=0x09,["ESC"]=0x1B,["ESCAPE"]=0x1B,["SPACE"]=0x20,
            ["BACKSPACE"]=0x08,["DELETE"]=0x2E,["UP"]=0x26,["DOWN"]=0x28,["LEFT"]=0x25,["RIGHT"]=0x27,
            ["HOME"]=0x24,["END"]=0x23,["PAGEUP"]=0x21,["PAGEDOWN"]=0x22,
            ["F1"]=0x70,["F2"]=0x71,["F3"]=0x72,["F4"]=0x73,["F5"]=0x74,["F6"]=0x75,
            ["F7"]=0x76,["F8"]=0x77,["F9"]=0x78,["F10"]=0x79,["F11"]=0x7A,["F12"]=0x7B
        };
        return map.TryGetValue(key, out vk);
    }
}
