using System.Windows;
using PodLink.App.Theming;
using PodLink.App.Windows;
using PodLink.Core.Diagnostics;
using PodLink.Core.Engine;
using PodLink.Core.Settings;

namespace PodLink.App;

public partial class App : Application
{
    private const string MutexName = "PodLink.SingleInstance";
    private const string ShowEventName = "PodLink.ShowFlyout";

    private Mutex? _mutex;
    private EventWaitHandle? _showEvent;
    private PodLinkEngine? _engine;
    private TrayIcon? _tray;
    private TrayFlyout? _flyout;
    private PodsPopup? _popup;
    private IslandToast? _toast;
    private EngineView? _lastView;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // 单实例：再次启动时唤起已运行实例的面板
        _mutex = new Mutex(true, MutexName, out bool first);
        if (!first)
        {
            try { EventWaitHandle.OpenExisting(ShowEventName).Set(); } catch { }
            Shutdown();
            return;
        }
        _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        new Thread(() =>
        {
            while (_showEvent.WaitOne()) Dispatcher.BeginInvoke(() => _flyout?.Toggle());
        }) { IsBackground = true }.Start();

        string dataDir = ResolveDataDir();
        Log.Init(Path.Combine(dataDir, "logs"));
        var settings = AppSettings.Load(Path.Combine(dataDir, "settings.json"));
        Log.Verbose = settings.VerboseLog;
        Log.Info($"PodLink 启动，数据目录 {dataDir}");
        DispatcherUnhandledException += (_, ex) => { Log.Error("界面异常", ex.Exception); ex.Handled = true; };

        ThemeManager.Init();

        _engine = new PodLinkEngine(settings);
        _flyout = new TrayFlyout(settings);
        _popup = new PodsPopup();
        _toast = new IslandToast();
        _tray = new TrayIcon();

        _tray.Clicked += () => _flyout.Toggle();
        _tray.ConnectClicked += _engine.ConnectNow;
        _tray.DisconnectClicked += _engine.DisconnectNow;
        _tray.ExitClicked += ExitApp;

        _flyout.ConnectRequested += _engine.ConnectNow;
        _flyout.DisconnectRequested += _engine.DisconnectNow;
        _flyout.SettingsChanged += _engine.ApplySettings;
        _flyout.ExitRequested += ExitApp;

        _popup.ConnectRequested += _engine.ConnectNow;
        _popup.DisconnectRequested += _engine.DisconnectNow;
        _popup.Dismissed += _engine.NotifyPopupClosed;

        _engine.StateChanged += v => Dispatcher.BeginInvoke(() => OnState(v));
        _engine.PopupRequested += () => Dispatcher.BeginInvoke(() => { if (_lastView is { } v) _popup.ShowFor(v); });
        _engine.PopupDismissRequested += () => Dispatcher.BeginInvoke(() => _popup.AnimateOut());
        _engine.ToastRequested += t => Dispatcher.BeginInvoke(() => ShowToast(t));

        if (e.Args.Contains("--demo"))
        {
            RunDemo(e.Args.Contains("--connected"));
            return;
        }
        _engine.Start();

        if (!e.Args.Contains("--background"))
            _toast.Present("PodLink 已在后台运行", "打开充电盒或戴上耳机即可自动连接", side: null);
    }

    /// <summary>演示模式：不启动引擎，用模拟数据展示界面（用于检查视觉效果）。</summary>
    private void RunDemo(bool connected)
    {
        var device = new Core.Audio.AppleAudioDevice(0x112233445566, 0x2027, "AirPods Pro", []);
        var pods = new Core.Models.PodsSnapshot
        {
            ModelId = 0x2027, BleAddress = 1, Rssi = -50, Timestamp = DateTime.UtcNow, StateKey = "",
            LeftBattery = 70, RightBattery = 80, CaseBattery = 15, CaseCharging = !connected, LeftCharging = true, RightCharging = true,
            LeftInCase = true, RightInCase = !connected, LidOpen = true, LinkState = Core.Ble.PodsLinkState.Idle,
        };
        var view = new EngineView(device, pods, connected ? PcLinkState.Connected : PcLinkState.Disconnected, false);
        OnState(view);
        _popup!.ShowFor(view);
        _toast!.Present("AirPods Pro", "已连接到此电脑", side: "70%");
        var t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        t.Tick += (_, _) => { t.Stop(); _flyout!.Toggle(); };
        t.Start();
    }

    private void OnState(EngineView v)
    {
        var prev = _lastView;
        _lastView = v;
        _tray?.Update(v);
        _flyout?.Update(v);
        if (_popup?.IsShowing == true) _popup.Update(v);

        bool popupOpen = _popup?.IsShowing == true;
        if (v.Link == PcLinkState.Connecting && !popupOpen)
        {
            // 连接中：常驻胶囊 + 分步进度，直到连上或失败
            if (prev?.Link != PcLinkState.Connecting || _toast?.IsBusy != true)
                _toast?.Present(v.DisplayName, ViewText.ConnectingText(v.Stage), busy: true);
            else if (prev.Stage != v.Stage)
                _toast?.UpdateMessage(ViewText.ConnectingText(v.Stage));
        }

        // 连接成功：弹窗没开时用顶部胶囊提示，并附电量
        if (prev?.Link == PcLinkState.Connecting && v.Link == PcLinkState.Connected && !popupOpen)
        {
            string? side = v.Pods is { } p && (p.LeftBattery ?? p.RightBattery) is int b ? $"{Math.Min(p.LeftBattery ?? b, p.RightBattery ?? b)}%" : null;
            _toast?.Present(v.DisplayName, "已连接到此电脑", side: side);
        }
        else if (prev?.Link == PcLinkState.Connecting && v.Link is PcLinkState.Disconnected or PcLinkState.NoDevice)
        {
            // 连接失败或超时：把常驻的进度胶囊换成可重试的提示
            if (_toast?.IsBusy == true || !popupOpen)
                _toast?.Present(v.DisplayName, "没能连上，耳机可能正被其他设备使用", "重试", _engine!.ConnectNow);
        }
        else if (v.Link != PcLinkState.Connecting && _toast?.IsBusy == true)
        {
            _toast.AnimateOut();
        }
    }

    private void ShowToast(ToastRequest t)
    {
        Action? action = t.Action switch
        {
            ToastAction.Connect => _engine!.ConnectNow,
            ToastAction.Disconnect => _engine!.DisconnectNow,
            _ => null,
        };
        _toast?.Present(t.Title, t.Message, t.ActionText, action, t.Side);
    }

    private static string ResolveDataDir()
    {
        // 优先放在程序目录（D 盘），不可写时退回到 LocalAppData
        string local = Path.Combine(AppContext.BaseDirectory, "data");
        try
        {
            Directory.CreateDirectory(local);
            string probe = Path.Combine(local, ".probe");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return local;
        }
        catch
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PodLink");
        }
    }

    private void ExitApp()
    {
        Log.Info("PodLink 退出");
        _engine?.Dispose();
        _tray?.Dispose();
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }
}
