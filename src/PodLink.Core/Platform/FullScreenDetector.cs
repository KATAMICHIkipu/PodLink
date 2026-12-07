using System.Runtime.InteropServices;
using System.Text;

namespace PodLink.Core.Platform;

/// <summary>判断用户是否正在全屏使用（游戏、全屏视频、演示），用于免打扰。</summary>
public static class FullScreenDetector
{
    public static bool IsActive()
    {
        try
        {
            // 系统自己的判断：全屏应用 / D3D 独占全屏 / 演示模式
            if (SHQueryUserNotificationState(out int state) == 0 && state is QunsBusy or QunsD3DFullScreen or QunsPresentation)
                return true;

            // 补充：前台窗口覆盖整个显示器（如浏览器 F11 全屏、无边框窗口化游戏）
            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            GetWindowThreadProcessId(fg, out uint pid);
            if (pid == Environment.ProcessId) return false;
            var cls = new StringBuilder(64);
            GetClassName(fg, cls, cls.Capacity);
            if (cls.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd") return false;
            if (!GetWindowRect(fg, out var wr)) return false;
            var mi = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(MonitorFromWindow(fg, 2 /* NEAREST */), ref mi)) return false;
            var m = mi.Monitor;
            return wr.Left <= m.Left && wr.Top <= m.Top && wr.Right >= m.Right && wr.Bottom >= m.Bottom;
        }
        catch
        {
            return false;
        }
    }

    private const int QunsBusy = 2, QunsD3DFullScreen = 3, QunsPresentation = 4;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("shell32.dll")] private static extern int SHQueryUserNotificationState(out int state);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr hWnd, StringBuilder name, int max);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(IntPtr hWnd, out Rect rect);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
}
