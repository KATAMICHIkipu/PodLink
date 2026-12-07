using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PodLink.App.Controls;
using PodLink.App.Interop;

namespace PodLink.App.Windows;

/// <summary>屏幕顶部的胶囊提示：从小胶囊弹性展开，数秒后收起。</summary>
public partial class IslandToast : Window
{
    private const double CollapsedWidth = 150;
    private readonly DispatcherTimer _timer = new();
    private Action? _action;
    private bool _closing;

    public IslandToast()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => WindowEffects.MakeToolWindow(this, noActivate: true);
        _timer.Tick += (_, _) => { if (!Island.IsMouseOver && !_dragging) AnimateOut(); };
        var bud = Glyphs.Bud(right: false, height: 20);
        if (bud is System.Windows.Shapes.Shape s) s.Fill = Brushes.White;
        IconHost.Content = bud;

        // 按住胶囊往上划即可收起（按钮自己处理点击，不会触发拖动）
        Island.MouseLeftButtonDown += OnDragStart;
        Island.MouseMove += OnDragMove;
        Island.MouseLeftButtonUp += (_, e) => { if (_dragging) { e.Handled = true; Island.ReleaseMouseCapture(); } };
        Island.LostMouseCapture += (_, _) => OnDragEnd();
    }

    private const double DismissDistance = 28;   // 上划超过这个距离松手即收起
    private const double DismissVelocity = 0.45; // 或者快速上甩（像素/毫秒）
    private bool _dragging;
    private double _dragStartY, _dragOffset, _lastY;
    private long _lastTick;
    private double _velocity;

    private void OnDragStart(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (_closing || Island.Opacity < 0.99) return;
        _dragging = true;
        _dragStartY = _lastY = e.GetPosition(this).Y;
        _lastTick = Environment.TickCount64;
        _velocity = 0;
        _dragOffset = 0;
        // 停住正在进行的动画，从当前位置开始跟手
        DropSlide.BeginAnimation(TranslateTransform.YProperty, null);
        DropSlide.Y = 0;
        Island.CaptureMouse();
        e.Handled = true;
    }

    private void OnDragMove(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!_dragging) return;
        double y = e.GetPosition(this).Y;
        long now = Environment.TickCount64;
        if (now > _lastTick) _velocity = (y - _lastY) / (now - _lastTick);
        _lastY = y; _lastTick = now;

        double dy = y - _dragStartY;
        // 往上跟手；往下有阻尼，只能轻微拉动
        _dragOffset = dy < 0 ? dy : 10 * (1 - Math.Exp(-dy / 30));
        DropSlide.Y = _dragOffset;
        Island.BeginAnimation(OpacityProperty, null);
        Island.Opacity = dy < 0 ? Math.Max(0.25, 1 + dy / 120) : 1;
    }

    private void OnDragEnd()
    {
        if (!_dragging) return;
        _dragging = false;
        bool flick = _velocity < -DismissVelocity && Environment.TickCount64 - _lastTick < 120;
        if (_dragOffset < -DismissDistance || flick)
        {
            SwipeAway();
            return;
        }
        // 回弹
        DropSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(380))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 },
        });
        Island.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(200)));
    }

    /// <summary>顺着上划方向滑出屏幕顶部。</summary>
    private void SwipeAway()
    {
        _closing = true;
        IsBusy = false;
        _timer.Stop();
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slide = new DoubleAnimation(-(Island.ActualHeight + 30), TimeSpan.FromMilliseconds(220)) { EasingFunction = ease };
        slide.Completed += (_, _) => { if (_closing) Hide(); };
        DropSlide.BeginAnimation(TranslateTransform.YProperty, slide);
        Island.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { EasingFunction = ease });
    }

    /// <summary>当前是否显示着"连接中"这类常驻提示。</summary>
    public bool IsBusy { get; private set; }

    /// <param name="side">右侧绿色小字（如电量），与操作按钮互斥。</param>
    /// <param name="busy">常驻并显示转圈，直到被下一条提示替换（用于连接进度）。</param>
    public void Present(string title, string message, string? actionText = null, Action? action = null, string? side = null, bool busy = false, bool warn = false)
    {
        SideText.Foreground = new SolidColorBrush(warn ? Color.FromRgb(0xFF, 0x9F, 0x0A) : Color.FromRgb(0x30, 0xD1, 0x58));
        TitleText.Text = title;
        MessageText.Text = message;
        _action = action;
        bool hasAction = actionText is not null && action is not null;
        ActionText.Text = actionText ?? "";
        ActionButton.Visibility = hasAction ? Visibility.Visible : Visibility.Collapsed;
        SideText.Text = hasAction || busy ? "" : side ?? "";
        SideText.Visibility = string.IsNullOrEmpty(SideText.Text) ? Visibility.Collapsed : Visibility.Visible;
        IsBusy = busy && !hasAction;
        Spinner.Visibility = IsBusy ? Visibility.Visible : Visibility.Collapsed;
        if (IsBusy)
            SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
        else
            SpinnerRotate.BeginAnimation(RotateTransform.AngleProperty, null);

        // 已经展开时只更新内容，不重播展开动画
        if (IsVisible && !_closing && Island.Opacity > 0.99)
        {
            Body.Measure(new Size(Width - 40, Height));
            double w = Math.Clamp(Body.DesiredSize.Width + 26, 300, Width - 40);
            Island.BeginAnimation(WidthProperty, new DoubleAnimation(w, TimeSpan.FromMilliseconds(320))
            {
                EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.3 },
            });
            RestartTimer(hasAction);
            return;
        }

        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - Width) / 2;
        Top = wa.Top;
        _closing = false;
        if (!IsVisible) Show();

        // 计算展开后的宽度
        Island.Width = double.NaN;
        Body.Measure(new Size(Width - 40, Height));
        double target = Math.Clamp(Body.DesiredSize.Width + 26, 300, Width - 40);

        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 };
        Island.BeginAnimation(WidthProperty, new DoubleAnimation(CollapsedWidth, target, TimeSpan.FromMilliseconds(520)) { EasingFunction = spring });
        Island.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(160)));
        DropSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-24, 0, TimeSpan.FromMilliseconds(420)) { EasingFunction = spring });
        Body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)) { BeginTime = TimeSpan.FromMilliseconds(170) });

        RestartTimer(hasAction);
    }

    private void RestartTimer(bool hasAction)
    {
        _timer.Stop();
        if (IsBusy) return; // 常驻，等待被替换
        _timer.Interval = TimeSpan.FromSeconds(hasAction ? 7 : 3.2);
        _timer.Start();
    }

    /// <summary>只更新第二行文字（连接进度），宽度按需平滑变化。</summary>
    public void UpdateMessage(string message)
    {
        if (!IsVisible || _closing || MessageText.Text == message) return;
        MessageText.Text = message;
        Body.Measure(new Size(Width - 40, Height));
        double target = Math.Clamp(Body.DesiredSize.Width + 26, 300, Width - 40);
        if (target > Island.ActualWidth + 1)
            Island.BeginAnimation(WidthProperty, new DoubleAnimation(target, TimeSpan.FromMilliseconds(260)) { EasingFunction = new CubicEase() });
    }

    public void AnimateOut()
    {
        if (!IsVisible || _closing) return;
        _closing = true;
        IsBusy = false;
        _timer.Stop();
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        Body.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));
        Island.BeginAnimation(WidthProperty, new DoubleAnimation(CollapsedWidth, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(60) });
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)) { BeginTime = TimeSpan.FromMilliseconds(220) };
        fade.Completed += (_, _) => { if (_closing) Hide(); };
        Island.BeginAnimation(OpacityProperty, fade);
        DropSlide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-24, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease, BeginTime = TimeSpan.FromMilliseconds(160) });
    }

    private void OnActionClick(object sender, RoutedEventArgs e)
    {
        _action?.Invoke();
        AnimateOut();
    }
}
