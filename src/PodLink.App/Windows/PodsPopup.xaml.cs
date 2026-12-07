using System.Diagnostics;
using System.Windows;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PodLink.App.Controls;
using PodLink.App.Interop;
using PodLink.App.Theming;
using PodLink.Core.Engine;

namespace PodLink.App.Windows;

/// <summary>开盖弹窗：从屏幕底部弹簧式升起，展示插画、三项电量与连接按钮。</summary>
public partial class PodsPopup : Window
{
    private readonly DispatcherTimer _autoHide = new() { Interval = TimeSpan.FromSeconds(12) };
    private EngineView? _view;
    private bool _closing;

    public event Action? ConnectRequested;
    public event Action? DisconnectRequested;
    public event Action? Dismissed;

    public PodsPopup()
    {
        InitializeComponent();
        LeftGauge.Glyph = Glyphs.Bud(right: false);
        RightGauge.Glyph = Glyphs.Bud(right: true);
        CaseGauge.Glyph = Glyphs.Case();
        Spotlight.Fill = ThemeManager.SpotlightBrush();
        ThemeManager.Changed += () => Spotlight.Fill = ThemeManager.SpotlightBrush();

        SourceInitialized += (_, _) => WindowEffects.MakeToolWindow(this, noActivate: true);
        _autoHide.Tick += (_, _) => { if (!IsMouseOver) AnimateOut(); };
        MouseEnter += (_, _) => _autoHide.Stop();
        MouseLeave += (_, _) => { _autoHide.Stop(); _autoHide.Start(); };
        SizeChanged += (_, _) => Reposition();
    }

    public bool IsShowing => IsVisible && !_closing;

    public void ShowFor(EngineView view)
    {
        Update(view);
        _closing = false;
        if (!IsVisible)
        {
            Show();
            Reposition();
            AnimateIn();
        }
        _autoHide.Stop();
        _autoHide.Start();
    }

    public void Update(EngineView view)
    {
        _view = view;
        TitleText.Text = view.DisplayName;
        var (status, tone) = ViewText.Status(view);
        SubtitleText.Text = $"{ViewText.ModelName(view)}  ·  {status}";
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ViewText.ToneBrushKey(tone));

        var p = view.Pods;
        LeftGauge.Update(p?.LeftBattery, p?.LeftCharging ?? false);
        RightGauge.Update(p?.RightBattery, p?.RightCharging ?? false);
        CaseGauge.Update(p?.CaseBattery, p?.CaseCharging ?? false);
        Art.Update(p?.LeftInCase ?? true, p?.RightInCase ?? true, p?.CaseBattery, p is not null && p.LidOpen && p.AnyInCase);

        switch (view.Link)
        {
            case PcLinkState.Connected:
                PrimaryButton.Style = (Style)FindResource("SubtleButton");
                PrimaryIcon.Text = "";
                PrimaryText.Text = "断开连接";
                PrimaryButton.IsEnabled = true;
                break;
            case PcLinkState.Connecting or PcLinkState.Disconnecting:
                PrimaryButton.Style = (Style)FindResource("AccentButton");
                PrimaryIcon.Text = "";
                PrimaryText.Text = view.Link == PcLinkState.Connecting ? "正在连接…" : "正在断开…";
                PrimaryButton.IsEnabled = false;
                break;
            case PcLinkState.NoDevice:
                PrimaryButton.Style = (Style)FindResource("AccentButton");
                PrimaryIcon.Text = "";
                PrimaryText.Text = "打开蓝牙设置";
                PrimaryButton.IsEnabled = true;
                break;
            default:
                PrimaryButton.Style = (Style)FindResource("AccentButton");
                PrimaryIcon.Text = "";
                PrimaryText.Text = "连接到此电脑";
                PrimaryButton.IsEnabled = true;
                break;
        }

        var hint = ViewText.Hint(view);
        HintText.Text = hint ?? "";
        HintText.Visibility = hint is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Reposition()
    {
        var wa = SystemParameters.WorkArea;
        Left = wa.Left + (wa.Width - ActualWidth) / 2;
        Top = wa.Bottom - ActualHeight - 6;
    }

    private void AnimateIn()
    {
        var spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.32 };
        Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty,
            new DoubleAnimation(90, 0, TimeSpan.FromMilliseconds(560)) { EasingFunction = spring });
        Scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(560)) { EasingFunction = spring });
        Scale.BeginAnimation(System.Windows.Media.ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0.94, 1, TimeSpan.FromMilliseconds(560)) { EasingFunction = spring });
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));

        // 插画轻微浮动
        ArtFloat.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, new DoubleAnimation(-3, 3, TimeSpan.FromSeconds(2.4))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        });

        LeftGauge.Replay();
        RightGauge.Replay();
        CaseGauge.Replay();
    }

    public void AnimateOut()
    {
        if (!IsVisible || _closing) return;
        _closing = true;
        _autoHide.Stop();
        var ease = new CubicEase { EasingMode = EasingMode.EaseIn };
        var slide = new DoubleAnimation(0, 70, TimeSpan.FromMilliseconds(240)) { EasingFunction = ease };
        slide.Completed += (_, _) =>
        {
            if (!_closing) return;
            Hide();
            ArtFloat.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, null);
            Dismissed?.Invoke();
        };
        Slide.BeginAnimation(System.Windows.Media.TranslateTransform.YProperty, slide);
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)));
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => AnimateOut();

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        switch (_view?.Link)
        {
            case PcLinkState.Connected: DisconnectRequested?.Invoke(); break;
            case PcLinkState.NoDevice: Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); break;
            default: ConnectRequested?.Invoke(); break;
        }
        _autoHide.Stop();
        _autoHide.Start();
    }
}
