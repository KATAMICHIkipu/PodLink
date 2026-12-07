using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PodLink.App.Theming;

namespace PodLink.App.Controls;

/// <summary>电量环：渐变描边、圆头端点，数值变化时平滑过渡（出现时从 0 增长）。</summary>
public sealed class BatteryRing : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(BatteryRing), new PropertyMetadata(-1.0, OnValueChanged));

    public static readonly DependencyProperty DisplayValueProperty = DependencyProperty.Register(
        nameof(DisplayValue), typeof(double), typeof(BatteryRing),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ChargingProperty = DependencyProperty.Register(
        nameof(Charging), typeof(bool), typeof(BatteryRing),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ThicknessProperty = DependencyProperty.Register(
        nameof(Thickness), typeof(double), typeof(BatteryRing),
        new FrameworkPropertyMetadata(4.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>0-100；小于 0 表示未知。</summary>
    public double Value { get => (double)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public double DisplayValue { get => (double)GetValue(DisplayValueProperty); set => SetValue(DisplayValueProperty, value); }
    public bool Charging { get => (bool)GetValue(ChargingProperty); set => SetValue(ChargingProperty, value); }
    public double Thickness { get => (double)GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }

    public BatteryRing()
    {
        ThemeManager.Changed += InvalidateVisual;
        IsVisibleChanged += (_, _) => { if (IsVisible) Replay(); };
    }

    /// <summary>重新播放从 0 增长的动画（弹窗出现时调用）。</summary>
    public void Replay()
    {
        BeginAnimation(DisplayValueProperty, null);
        DisplayValue = 0;
        AnimateTo(Math.Max(0, Value), 900);
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ring = (BatteryRing)d;
        ring.AnimateTo(Math.Max(0, (double)e.NewValue), 600);
    }

    private void AnimateTo(double target, int ms)
    {
        var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        BeginAnimation(DisplayValueProperty, anim);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight);
        if (size <= 0) return;
        double t = Thickness;
        double r = (size - t) / 2;
        var center = new Point(ActualWidth / 2, ActualHeight / 2);

        var track = new Pen(Res("Track"), t);
        dc.DrawEllipse(null, track, center, r, r);

        double v = Math.Clamp(DisplayValue, 0, 100);
        if (Value < 0 || v <= 0.5) return;

        Brush brush = Charging ? Res("SuccessRing") : Value <= 20 ? Res("DangerRing") : Res("RingNeutral");
        var pen = new Pen(brush, t) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

        if (v >= 99.9)
        {
            dc.DrawEllipse(null, pen, center, r, r);
            return;
        }
        double angle = v / 100 * 360;
        var start = PointOn(center, r, 0);
        var end = PointOn(center, r, angle);
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(start, false, false);
            ctx.ArcTo(end, new Size(r, r), 0, angle > 180, SweepDirection.Clockwise, true, true);
        }
        geo.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    private static Point PointOn(Point c, double r, double deg)
    {
        double rad = (deg - 90) * Math.PI / 180;
        return new Point(c.X + r * Math.Cos(rad), c.Y + r * Math.Sin(rad));
    }

    private Brush Res(string key) => TryFindResource(key) as Brush ?? Brushes.Gray;
}
