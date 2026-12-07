using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PodLink.App.Controls;
using PodLink.App.Interop;
using PodLink.App.Theming;
using PodLink.Core.Diagnostics;
using PodLink.Core.Engine;
using PodLink.Core.Settings;

namespace PodLink.App.Windows;

/// <summary>托盘面板：设备状态、电量、连接按钮、自动连接策略与行为开关。</summary>
public partial class TrayFlyout : Window
{
    private readonly AppSettings _settings;
    private EngineView? _view;
    private bool _loading;
    private DateTime _hiddenAt;

    public event Action? ConnectRequested;
    public event Action? DisconnectRequested;
    public event Action? SettingsChanged;
    public event Action? ExitRequested;

    public TrayFlyout(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        LeftGauge.Glyph = Glyphs.Bud(false, 16);
        RightGauge.Glyph = Glyphs.Bud(true, 16);
        CaseGauge.Glyph = Glyphs.Case(16);
        Spotlight.Fill = ThemeManager.SpotlightBrush();
        ThemeManager.Changed += () => Spotlight.Fill = ThemeManager.SpotlightBrush();
        SourceInitialized += (_, _) => WindowEffects.MakeToolWindow(this, noActivate: false);
        Deactivated += (_, _) => AnimateOut();
        LoadSettings();
    }

    /// <summary>刚因失焦关闭时，托盘点击不应立即重新打开（避免"点图标关不掉"）。</summary>
    public bool RecentlyHidden => DateTime.UtcNow - _hiddenAt < TimeSpan.FromMilliseconds(350);

    public void Toggle()
    {
        if (IsVisible) { AnimateOut(); return; }
        if (RecentlyHidden) return;
        LoadSettings();
        Show();
        UpdateLayout();
        var wa = SystemParameters.WorkArea;
        Left = wa.Right - ActualWidth;
        Top = wa.Bottom - ActualHeight;
        Activate();
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(40, 0, TimeSpan.FromMilliseconds(380))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        });
        Root.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(200)));
        LeftGauge.Replay();
        RightGauge.Replay();
        CaseGauge.Replay();
    }

    private void AnimateOut()
    {
        if (!IsVisible) return;
        _hiddenAt = DateTime.UtcNow;
        var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(140));
        anim.Completed += (_, _) => Hide();
        Root.BeginAnimation(OpacityProperty, anim);
        Slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(16, TimeSpan.FromMilliseconds(140)));
    }

    public void Update(EngineView view)
    {
        _view = view;
        NameText.Text = view.DisplayName;
        ModelText.Text = ViewText.ModelName(view);
        var (status, tone) = ViewText.Status(view);
        StatusText.Text = status;
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, ViewText.ToneBrushKey(tone));

        var p = view.Pods;
        LeftGauge.Update(p?.LeftBattery, p?.LeftCharging ?? false);
        RightGauge.Update(p?.RightBattery, p?.RightCharging ?? false);
        CaseGauge.Update(p?.CaseBattery, p?.CaseCharging ?? false);
        Art.Update(p?.LeftInCase ?? true, p?.RightInCase ?? true, p?.CaseBattery, p is not null && p.AnyInCase && p.LidOpen);

        switch (view.Link)
        {
            case PcLinkState.Connected:
                PrimaryButton.Style = (Style)FindResource("SubtleButton");
                PrimaryIcon.Text = ""; PrimaryText.Text = "断开连接"; PrimaryButton.IsEnabled = true;
                break;
            case PcLinkState.Connecting or PcLinkState.Disconnecting:
                PrimaryButton.Style = (Style)FindResource("AccentButton");
                PrimaryIcon.Text = ""; PrimaryText.Text = view.Link == PcLinkState.Connecting ? "正在连接…" : "正在断开…";
                PrimaryButton.IsEnabled = false;
                break;
            case PcLinkState.NoDevice:
                PrimaryButton.Style = (Style)FindResource("AccentButton");
                PrimaryIcon.Text = ""; PrimaryText.Text = "打开蓝牙设置以配对"; PrimaryButton.IsEnabled = true;
                break;
            default:
                PrimaryButton.Style = (Style)FindResource("AccentButton");
                PrimaryIcon.Text = ""; PrimaryText.Text = "连接到此电脑"; PrimaryButton.IsEnabled = true;
                break;
        }
    }

    private void LoadSettings()
    {
        _loading = true;
        ModeSmart.IsChecked = _settings.Mode == ConnectMode.Smart;
        ModePc.IsChecked = _settings.Mode == ConnectMode.PreferPc;
        ModeManual.IsChecked = _settings.Mode == ConnectMode.Manual;
        OptPopup.IsChecked = _settings.ShowLidPopup;
        OptLidConnect.IsChecked = _settings.ConnectOnLidOpen;
        OptPause.IsChecked = _settings.PauseOnEarRemoval;
        OptAudio.IsChecked = _settings.AutoSwitchOnPcAudio;
        OptLock.IsChecked = _settings.ReleaseOnLock;
        OptDefault.IsChecked = _settings.SetAsDefaultOutput;
        OptMic.IsChecked = _settings.SetAsDefaultMic;
        OptLeak.IsChecked = _settings.PreventSpeakerLeak;
        OptChime.IsChecked = _settings.ConnectChime;
        OptStartup.IsChecked = AutoStart.IsEnabled;
        UpdateModeHint();
        _loading = false;
    }

    private void UpdateModeHint() => ModeHint.Text = _settings.Mode switch
    {
        ConnectMode.Smart => "在电脑前戴上耳机，或电脑开始播放声音时自动连接；耳机正被手机播放或通话时不抢占。",
        ConnectMode.PreferPc => "戴上耳机即连接到此电脑（通话中除外）。",
        _ => "只显示弹窗和电量，由你手动连接。",
    };

    private void OnModeChecked(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.Mode = sender == ModePc ? ConnectMode.PreferPc : sender == ModeManual ? ConnectMode.Manual : ConnectMode.Smart;
        UpdateModeHint();
        SettingsChanged?.Invoke();
    }

    private void OnToggle(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.ShowLidPopup = OptPopup.IsChecked == true;
        _settings.ConnectOnLidOpen = OptLidConnect.IsChecked == true;
        _settings.PauseOnEarRemoval = OptPause.IsChecked == true;
        _settings.ResumeOnEarInsert = OptPause.IsChecked == true;
        _settings.AutoSwitchOnPcAudio = OptAudio.IsChecked == true;
        _settings.ReleaseOnLock = OptLock.IsChecked == true;
        _settings.SetAsDefaultOutput = OptDefault.IsChecked == true;
        _settings.SetAsDefaultMic = OptMic.IsChecked == true;
        _settings.PreventSpeakerLeak = OptLeak.IsChecked == true;
        _settings.ConnectChime = OptChime.IsChecked == true;
        if (sender == OptStartup)
        {
            try { AutoStart.Set(OptStartup.IsChecked == true); }
            catch (Exception ex) { Log.Error("设置开机启动失败", ex); }
            _settings.LaunchAtStartup = AutoStart.IsEnabled;
        }
        SettingsChanged?.Invoke();
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        switch (_view?.Link)
        {
            case PcLinkState.Connected: DisconnectRequested?.Invoke(); break;
            case PcLinkState.NoDevice: OnBluetoothSettings(sender, e); break;
            default: ConnectRequested?.Invoke(); break;
        }
    }

    private void OnBluetoothSettings(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true });

    private void OnOpenLog(object sender, RoutedEventArgs e)
    {
        if (Log.FilePath is { } path && File.Exists(path))
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }

    private void OnExit(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
}
