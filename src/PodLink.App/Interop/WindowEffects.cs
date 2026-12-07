using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PodLink.App.Interop;

internal static class WindowEffects
{
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x80;
    private const int WS_EX_NOACTIVATE = 0x08000000;

    /// <summary>不出现在 Alt+Tab；noActivate 时点击也不抢焦点（弹窗/提示条用）。</summary>
    public static void MakeToolWindow(Window w, bool noActivate)
    {
        var hwnd = new WindowInteropHelper(w).EnsureHandle();
        int ex = GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_TOOLWINDOW;
        if (noActivate) ex |= WS_EX_NOACTIVATE;
        SetWindowLong(hwnd, GWL_EXSTYLE, ex);
    }
}
