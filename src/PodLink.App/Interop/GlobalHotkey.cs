using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace PodLink.App.Interop;

/// <summary>系统级快捷键（RegisterHotKey），支持单个按键或修饰键组合。</summary>
internal sealed class GlobalHotkey : IDisposable
{
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0xB0D1;
    private const uint ModNoRepeat = 0x4000;

    private readonly HwndSource _source;
    private bool _registered;

    public event Action? Pressed;

    public GlobalHotkey()
    {
        // 仅接收消息的隐藏窗口
        _source = new HwndSource(new HwndSourceParameters("PodLinkHotkey")
        {
            Width = 0, Height = 0, WindowStyle = 0, ParentWindow = new IntPtr(-3) /* HWND_MESSAGE */,
        });
        _source.AddHook(Hook);
    }

    /// <param name="modifiers">Alt=1 Ctrl=2 Shift=4 Win=8（与 WPF ModifierKeys 数值一致）。</param>
    /// <param name="virtualKey">0 表示清除快捷键。</param>
    /// <returns>注册成功（或已清除）返回 true；被其他程序占用返回 false。</returns>
    public bool Register(int modifiers, int virtualKey)
    {
        Unregister();
        if (virtualKey == 0) return true;
        _registered = RegisterHotKey(_source.Handle, HotkeyId, (uint)modifiers | ModNoRepeat, (uint)virtualKey);
        return _registered;
    }

    public void Unregister()
    {
        if (!_registered) return;
        UnregisterHotKey(_source.Handle, HotkeyId);
        _registered = false;
    }

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        Unregister();
        _source.RemoveHook(Hook);
        _source.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
