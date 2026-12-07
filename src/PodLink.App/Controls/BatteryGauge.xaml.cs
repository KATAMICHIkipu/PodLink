using System.Windows;
using System.Windows.Controls;

namespace PodLink.App.Controls;

/// <summary>电量环 + 中央图形 + 百分比 + 标签。</summary>
public partial class BatteryGauge : UserControl
{
    public BatteryGauge()
    {
        InitializeComponent();
    }

    public object? Glyph
    {
        get => GlyphHost.Content;
        set => GlyphHost.Content = value;
    }

    public string Label
    {
        get => Caption.Text;
        set => Caption.Text = value;
    }

    public double RingSize
    {
        get => RingHost.Width;
        set { RingHost.Width = RingHost.Height = value; Ring.Thickness = value >= 48 ? 4.5 : 3.5; }
    }

    public double PercentFontSize
    {
        get => Percent.FontSize;
        set => Percent.FontSize = value;
    }

    public void Update(int? value, bool charging)
    {
        Ring.Value = value ?? -1;
        Ring.Charging = charging;
        Percent.Text = value is null ? "—" : $"{value}%";
        Percent.Opacity = value is null ? 0.45 : 1;
        Bolt.Visibility = charging && value is not null ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Replay() => Ring.Replay();
}
