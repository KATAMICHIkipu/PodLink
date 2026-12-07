using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace PodLink.App.Theming;

/// <summary>
/// 设计系统：跟随系统深浅色，所有颜色以 DynamicResource 提供。
/// 品牌色为与图标一致的蓝紫渐变。
/// </summary>
internal static class ThemeManager
{
    public static bool IsDark { get; private set; }
    public static bool TaskbarDark { get; private set; }
    public static event Action? Changed;

    public static void Init()
    {
        Apply();
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category is UserPreferenceCategory.General or UserPreferenceCategory.Color or UserPreferenceCategory.VisualStyle)
                Application.Current.Dispatcher.BeginInvoke(Apply);
        };
    }

    private static bool ReadLight(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue(name) is not int v || v != 0;
    }

    private static void Apply()
    {
        IsDark = !ReadLight("AppsUseLightTheme");
        TaskbarDark = !ReadLight("SystemUsesLightTheme");
        var r = Application.Current.Resources;

        void Solid(string key, uint argb) => r[key] = Freeze(new SolidColorBrush(C(argb)));
        void Vertical(string key, uint top, uint bottom) =>
            r[key] = Freeze(new LinearGradientBrush(C(top), C(bottom), 90));

        if (IsDark)
        {
            Vertical("SurfaceBrush", 0xF72C2C33, 0xF71A1A1F);
            Vertical("SurfaceStrokeBrush", 0x38FFFFFF, 0x0AFFFFFF);
            Solid("Text", 0xFFF5F5F7);
            Solid("TextSecondary", 0xFFA1A1A6);
            Solid("TextTertiary", 0xFF6E6E73);
            Solid("Track", 0x22FFFFFF);
            Solid("SubtleFill", 0x14FFFFFF);
            Solid("SubtleFillHover", 0x22FFFFFF);
            Solid("SubtleFillPressed", 0x0CFFFFFF);
            Solid("CardFill", 0x0DFFFFFF);
            Solid("CardStroke", 0x14FFFFFF);
            Solid("Divider", 0x14FFFFFF);
            Solid("SegmentSelected", 0x2EFFFFFF);
            Solid("Success", 0xFF30D158);
            Solid("Danger", 0xFFFF453A);
            Vertical("RingNeutral", 0xFFFFFFFF, 0xFFC7C7CC);
            Solid("ShadowColor", 0xFF000000);
            r["ShadowOpacity"] = 0.55;
            Solid("SpotlightCenter", 0x404F7BFF);
        }
        else
        {
            Vertical("SurfaceBrush", 0xF8FFFFFF, 0xF8F2F2F7);
            Vertical("SurfaceStrokeBrush", 0x18000000, 0x10000000);
            Solid("Text", 0xFF1D1D1F);
            Solid("TextSecondary", 0xFF6E6E73);
            Solid("TextTertiary", 0xFFA1A1A6);
            Solid("Track", 0x16000000);
            Solid("SubtleFill", 0x0B000000);
            Solid("SubtleFillHover", 0x14000000);
            Solid("SubtleFillPressed", 0x06000000);
            Solid("CardFill", 0xB0FFFFFF);
            Solid("CardStroke", 0x0F000000);
            Solid("Divider", 0x12000000);
            Solid("SegmentSelected", 0xFFFFFFFF);
            Solid("Success", 0xFF34C759);
            Solid("Danger", 0xFFFF3B30);
            Vertical("RingNeutral", 0xFF3A3A3C, 0xFF1D1D1F);
            Solid("ShadowColor", 0xFF1A2440);
            r["ShadowOpacity"] = 0.22;
            Solid("SpotlightCenter", 0x305A8CFF);
        }

        // 品牌渐变（与图标一致）
        r["AccentBrush"] = Freeze(new LinearGradientBrush(C(0xFF2F8BFF), C(0xFF6A5CF0), new Point(0, 0), new Point(1, 1)));
        r["AccentHoverBrush"] = Freeze(new LinearGradientBrush(C(0xFF4A9BFF), C(0xFF7D70F5), new Point(0, 0), new Point(1, 1)));
        Solid("Accent", 0xFF3D7BFF);
        Solid("OnAccent", 0xFFFFFFFF);
        r["SuccessRing"] = Freeze(new LinearGradientBrush(C(0xFF5BE37D), C(0xFF28B44A), 90));
        r["DangerRing"] = Freeze(new LinearGradientBrush(C(0xFFFF6B61), C(0xFFE8322A), 90));
        r["ShadowColorValue"] = ((SolidColorBrush)r["ShadowColor"]).Color;

        Changed?.Invoke();
    }

    /// <summary>插画背后的聚光灯光晕。</summary>
    public static Brush SpotlightBrush()
    {
        var center = Application.Current.Resources["SpotlightCenter"] is SolidColorBrush b ? b.Color : Colors.Transparent;
        var brush = new RadialGradientBrush(center, Color.FromArgb(0, center.R, center.G, center.B));
        brush.Freeze();
        return brush;
    }

    public static Color C(uint argb) => Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb);

    private static Brush Freeze(Brush b) { b.Freeze(); return b; }
}
