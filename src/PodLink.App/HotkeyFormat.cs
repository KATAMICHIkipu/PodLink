using System.Windows.Input;

namespace PodLink.App;

/// <summary>快捷键的显示文字与合法性判断。</summary>
internal static class HotkeyFormat
{
    public static string Format(int modifiers, int virtualKey)
    {
        if (virtualKey == 0) return "未设置";
        string mods = Modifiers((ModifierKeys)modifiers);
        string key = KeyName(KeyInterop.KeyFromVirtualKey(virtualKey));
        return mods.Length == 0 ? key : $"{mods} + {key}";
    }

    public static string Modifiers(ModifierKeys m)
    {
        var parts = new List<string>();
        if (m.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (m.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (m.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (m.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        return string.Join(" + ", parts);
    }

    public static bool IsModifierKey(Key k) => k is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;

    /// <summary>
    /// 不带修饰键（或只带 Shift）时会影响正常打字的键：字母、数字、标点、空格、回车、方向键等。
    /// 这类键必须配合 Ctrl / Alt / Win 使用；F1–F24、Pause、Insert、媒体键等可以单独使用。
    /// </summary>
    public static bool IsTypingKey(Key k) =>
        k is >= Key.A and <= Key.Z
        or >= Key.D0 and <= Key.D9
        or >= Key.NumPad0 and <= Key.Divide
        or >= Key.Oem1 and <= Key.OemBackslash
        or Key.Space or Key.Enter or Key.Tab or Key.Back or Key.Delete or Key.Escape or Key.CapsLock
        or Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown;

    private static string KeyName(Key k) => k switch
    {
        >= Key.D0 and <= Key.D9 => ((char)('0' + (k - Key.D0))).ToString(),
        >= Key.NumPad0 and <= Key.NumPad9 => $"Num{k - Key.NumPad0}",
        Key.Space => "空格",
        Key.Enter => "Enter",
        Key.Pause => "Pause",
        Key.Scroll => "ScrollLock",
        Key.Snapshot => "PrintScreen",
        Key.PageUp => "PageUp",
        Key.PageDown => "PageDown",
        Key.Insert => "Insert",
        Key.Apps => "菜单键",
        Key.OemTilde => "`",
        Key.OemMinus => "-",
        Key.OemPlus => "=",
        Key.OemComma => ",",
        Key.OemPeriod => ".",
        Key.OemQuestion => "/",
        Key.OemSemicolon => ";",
        Key.OemQuotes => "'",
        Key.OemOpenBrackets => "[",
        Key.OemCloseBrackets => "]",
        Key.OemPipe => "\\",
        Key.MediaPlayPause => "播放/暂停键",
        Key.MediaNextTrack => "下一曲键",
        Key.MediaPreviousTrack => "上一曲键",
        Key.MediaStop => "停止键",
        Key.VolumeMute => "静音键",
        Key.VolumeUp => "音量+",
        Key.VolumeDown => "音量-",
        Key.LaunchApplication1 => "应用键1",
        Key.LaunchApplication2 => "应用键2",
        _ => k.ToString(),
    };
}
