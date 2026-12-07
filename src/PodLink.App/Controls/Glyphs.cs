using System.Windows;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace PodLink.App.Controls;

/// <summary>电量环中央的小图标：左耳、右耳、充电盒。</summary>
internal static class Glyphs
{
    public static FrameworkElement Bud(bool right, double height = 20)
    {
        var g = new GeometryGroup { FillRule = FillRule.Nonzero };
        g.Children.Add(new EllipseGeometry(new Point(8, 6.5), 5.6, 5.0));
        g.Children.Add(new RectangleGeometry(new Rect(9.0, 6.0, 3.8, 12.0), 1.9, 1.9));
        g.Children.Add(new EllipseGeometry(new Point(2.9, 8.2), 2.3, 2.7));
        var p = new Path
        {
            Data = g,
            Height = height,
            Stretch = Stretch.Uniform,
            Opacity = 0.9,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = right ? new ScaleTransform(-1, 1) : Transform.Identity,
        };
        p.SetResourceReference(Shape.FillProperty, "Text");
        return p;
    }

    public static FrameworkElement Case(double width = 20)
    {
        var g = new GeometryGroup();
        g.Children.Add(new RectangleGeometry(new Rect(0.8, 0.8, 18.4, 14.4), 5.2, 5.2));
        g.Children.Add(new LineGeometry(new Point(1, 5.6), new Point(19, 5.6)));
        var p = new Path
        {
            Data = g,
            Width = width,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.6,
            Opacity = 0.9,
        };
        p.SetResourceReference(Shape.StrokeProperty, "Text");
        return p;
    }
}
