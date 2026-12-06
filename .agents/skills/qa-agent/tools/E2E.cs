using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;

public static class E2E
{
    const int MOUSEEVENTF_LEFTDOWN = 0x0002, MOUSEEVENTF_LEFTUP = 0x0004;

    [DllImport("user32.dll", EntryPoint="SetCursorPos")] static extern bool setCursorPos(int x, int y);
    [DllImport("user32.dll", EntryPoint="mouse_event")] static extern void mouseEvent(uint flags, uint dx, uint dy, uint data, IntPtr extra);
    [DllImport("user32.dll", EntryPoint="FindWindowW")] static extern IntPtr findWindowW(string cls, string title);
    [DllImport("user32.dll", EntryPoint="GetWindowRect")] static extern bool getWindowRect(IntPtr h, out RECT r);
    [DllImport("user32.dll", EntryPoint="SetForegroundWindow")] static extern bool setForegroundWindow(IntPtr h);
    [DllImport("user32.dll", EntryPoint="ShowWindow")] static extern bool showWindow(IntPtr h, int cmd);
    [DllImport("user32.dll", EntryPoint="GetWindowThreadProcessId")] static extern uint getWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll", EntryPoint="GetForegroundWindow")] static extern IntPtr getForegroundWindow();
    [DllImport("user32.dll", EntryPoint="SetProcessDpiAwarenessContext")] static extern bool setProcessDpiAwarenessContext(IntPtr v);
    [DllImport("shcore.dll")] static extern int setProcessDpiAwareness(int v);
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }

    public static void Init()
    {
        // PER_MONITOR_AWARE_V2 so UIA rects are physical pixels (1:1 with BitBlt)
        try { setProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch { setProcessDpiAwareness(2); }
    }

    public static IntPtr FindWindowByProcess(int pid)
    {
        foreach (var p in Process.GetProcesses())
        {
            if (p.Id == pid && !IntPtr.Zero.Equals(p.MainWindowHandle)) return p.MainWindowHandle;
        }
        return IntPtr.Zero;
    }

    public static void Click(int x, int y)
    {
        // SendInput with a single MOUSEINPUT carrying LEFTDOWN|LEFTUP.
        // WinUI 3's CoreWindow ignores the legacy mouse_event API entirely;
        // SendInput is the only synthetic-click path it accepts.
        setCursorPos(x, y);
        System.Threading.Thread.Sleep(150);
        var input = new INPUT
        {
            type = 0, // INPUT_MOUSE
            U = new MOUSEINPUT
            {
                dx = (int)(((long)x * 65536) / getSystemMetrics(0)),
                dy = (int)(((long)y * 65536) / getSystemMetrics(1)),
                dwFlags = 0x0002 | 0x0004 | 0x8000, // LEFTDOWN | LEFTUP | ABSOLUTE
                time = 0,
                dwExtraInfo = IntPtr.Zero
            }
        };
        uint sent = SendInput(1, new[] { input }, Marshal.SizeOf(typeof(INPUT)));
        System.Threading.Thread.Sleep(100);
        // Split down/up as two separate SendInput calls (some stacks drop combined events).
        var down = input;
        down.U.dwFlags = 0x0002 | 0x8000; // LEFTDOWN | ABSOLUTE
        SendInput(1, new[] { down }, Marshal.SizeOf(typeof(INPUT)));
        System.Threading.Thread.Sleep(60);
        var up = input;
        up.U.dwFlags = 0x0004 | 0x8000; // LEFTUP | ABSOLUTE
        SendInput(1, new[] { up }, Marshal.SizeOf(typeof(INPUT)));
        System.Threading.Thread.Sleep(300);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public IntPtr dwExtraInfo; }
    [StructLayout(LayoutKind.Sequential)]
    public struct INPUT { public uint type; public MOUSEINPUT U; }
    [DllImport("user32.dll", EntryPoint="SendInput")] static extern uint sendInput(uint cInputs, INPUT[] pInputs, int cbSize);
    [DllImport("user32.dll", EntryPoint="GetSystemMetrics")] static extern int getSystemMetrics(int index);
    static uint SendInput(uint cInputs, INPUT[] pInputs, int cbSize)
    {
        return sendInput(cInputs, pInputs, cbSize);
    }

    public static void ClickCenter(AutomationElement el)
    {
        var r = el.Current.BoundingRectangle;
        Click((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
    }

    public static void Screenshot(Rectangle rect, string path)
    {
        Bitmap bmp = new Bitmap(rect.Width, rect.Height, PixelFormat.Format32bppArgb);
        Graphics g = Graphics.FromImage(bmp);
        g.CopyFromScreen(rect.X, rect.Y, 0, 0, rect.Size);
        g.Dispose();
        bmp.Save(path, ImageFormat.Png);
        bmp.Dispose();
    }

    public static void ScreenshotWindow(IntPtr hwnd, string path)
    {
        RECT rr;
        getWindowRect(hwnd, out rr);
        var r = rr;
        Screenshot(new Rectangle(r.L, r.T, r.R - r.L, r.B - r.T), path);
    }

    public static List<AutomationElement> DumpTree(AutomationElement root, int maxDepth = 12)
    {
        var outp = new List<AutomationElement>();
        Walk(root, 0, outp, maxDepth);
        return outp;
    }

    static void Walk(AutomationElement e, int d, List<AutomationElement> outp, int maxDepth)
    {
        outp.Add(e);
        if (d >= maxDepth) return;
        var children = e.FindAll(TreeScope.Children, Condition.TrueCondition);
        
        foreach (AutomationElement c in children)
        {
            try { Walk(c, d + 1, outp, maxDepth); } catch { }
        }
    }

    public static string Describe(AutomationElement e)
    {
        string name = "";
        try { name = e.Current.Name ?? ""; } catch { }
        string ct = "";
        try { ct = e.Current.ControlType.ProgrammaticName.Replace("ControlType.", ""); } catch { }
        var r = e.Current.BoundingRectangle;
        string cls = "";
        try { cls = e.Current.ClassName ?? ""; } catch { }
        return string.Format("{0} | '{1}' | {2} | ({3},{4}) {5}x{6}", ct, name, cls, r.X, r.Y, r.Width, r.Height);
    }
}
