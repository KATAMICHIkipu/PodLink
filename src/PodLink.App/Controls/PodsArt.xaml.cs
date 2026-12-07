using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace PodLink.App.Controls;

public partial class PodsArt : UserControl
{
    private static readonly Color Green = Color.FromRgb(0x34, 0xC7, 0x59);
    private static readonly Color Amber = Color.FromRgb(0xFF, 0x9F, 0x0A);

    public PodsArt()
    {
        InitializeComponent();
    }

    /// <summary>耳机在盒中显示实体，不在盒中（已取出）时淡化。</summary>
    public void Update(bool leftInCase, bool rightInCase, int? caseBattery, bool ledOn)
    {
        Fade(LeftBud, leftInCase ? 1 : 0.14);
        Fade(RightBud, rightInCase ? 1 : 0.14);
        var c = caseBattery is <= 20 ? Amber : Green;
        Led.Fill = new SolidColorBrush(c);
        if (Led.Effect is DropShadowEffect fx) fx.Color = c;
        Fade(Led, ledOn ? 1 : 0);
    }

    private static void Fade(UIElement e, double to)
    {
        if (Math.Abs(e.Opacity - to) < 0.01) return;
        e.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(350)));
    }
}
