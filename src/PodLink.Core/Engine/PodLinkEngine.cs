using System.Threading.Channels;
using Microsoft.Win32;
using PodLink.Core.Audio;
using PodLink.Core.Ble;
using PodLink.Core.Diagnostics;
using PodLink.Core.Media;
using PodLink.Core.Models;
using PodLink.Core.Platform;
using PodLink.Core.Settings;

namespace PodLink.Core.Engine;

public enum PcLinkState { NoDevice, Disconnected, Connecting, Connected, Disconnecting }

/// <summary>连接进度：建立蓝牙链路 → 准备音频 → 准备麦克风。</summary>
public enum ConnectStage { None, Link, Audio, Mic }

/// <summary>给界面的只读状态视图。</summary>
public sealed record EngineView(
    AppleAudioDevice? Device,
    PodsSnapshot? Pods,
    PcLinkState Link,
    bool PcAudioActive,
    ConnectStage Stage = ConnectStage.None)
{
    public string DisplayName => Device?.Name ?? Pods?.Model.Name ?? "AirPods";
    public PodsModelInfo? Model => Pods?.Model ?? (Device is null ? null : AirPodsModels.Get(Device.ProductId));
}

public enum ToastAction { None, Connect, Disconnect, Diagnose }

/// <param name="Warning">右侧小字用警示色（如低电量）。</param>
/// <param name="Minor">次要提示：全屏时不显示。</param>
public sealed record ToastRequest(string Title, string Message, ToastAction Action = ToastAction.None, string? ActionText = null,
    string? Side = null, bool Warning = false, bool Minor = false);

/// <summary>一次连接尝试的记录（用于诊断）。</summary>
public sealed record ConnectRecord(DateTime At, string Reason, double? Seconds, bool? MicReady, string Result);

/// <summary>
/// 核心策略引擎：把 BLE 广播（开盖/入耳/对端状态）、本机连接状态、电脑音频活动、锁屏等
/// 输入串行化处理（单线程 actor），产出连接/断开/暂停/弹窗等动作。
/// </summary>
public sealed class PodLinkEngine : IDisposable
{
    private enum ConnectReason { Wear, PcAudio, Manual, Unlock, LidOpen }

    private readonly Channel<Func<Task>> _queue = Channel.CreateUnbounded<Func<Task>>(new() { SingleReader = true });
    private readonly PodsScanner _scanner = new();
    private readonly BluetoothAudioManager _audio = new();
    private readonly MediaController _media = new();
    private readonly AppSettings _settings;
    private Timer? _timer;
    private CancellationTokenSource _cts = new();

    // —— 状态（只在 actor 线程上读写）——
    private AppleAudioDevice? _device;
    private PodsSnapshot? _pods;
    private PcLinkState _link = PcLinkState.NoDevice;
    private DateTime _linkActionAt;
    private readonly HashSet<string> _connectSent = new(StringComparer.OrdinalIgnoreCase);
    private string _lastEpStates = "";
    private bool _weInitiatedDisconnect;
    private DateTime _lastDiscovery = DateTime.MinValue;
    private DateTime _lastLinkPoll = DateTime.MinValue;

    private int _earCommitted = -1;      // 已确认的入耳数量
    private int _earCandidate = -1;      // 待确认的入耳数量（需连续两次一致）
    private int _earBeforePause;         // 暂停时的入耳数量，用于恢复
    private bool _takenOver;             // 被其他设备抢走，戴着期间不自动抢回
    private DateTime _takenOverAt;
    private bool _manualHold;            // 用户手动断开，摘下前不自动连接
    private bool _sessionLocked;
    private bool? _bothInCase;           // 已确认的"两只都在盒中"状态（null = 未知）
    private bool _caseCandidate;

    private DateTime _lastPopupAt = DateTime.MinValue;
    private bool _popupOpen;

    // —— 防外放 / 默认设备 / 提示音 ——
    private readonly MediaController _switchMedia = new(); // 连接过程中暂停的媒体，连上后恢复
    private ConnectStage _stage;
    private bool _guarded;
    private string? _mutedSpeaker;
    private DateTime? _chimeUntil;
    private DateTime? _micUntil;
    private readonly Dictionary<(bool Render, AudioRole Role), string> _savedDefaults = new();

    // —— 电量提醒 / 诊断 ——
    private int _lowNotified = 100;          // 本轮放电已提醒过的最低档位（100 = 未提醒）
    private readonly List<ConnectRecord> _history = new();
    private DateTime _attemptAt;
    private string _attemptReason = "";
    private double? _attemptSeconds;
    private bool _warnedSlow, _warnedMic;   // 每次运行只主动提示一次

    private readonly Queue<bool> _audioSamples = new();
    private bool _pcAudioActive;
    private DateTime _pcAudioSilentSince = DateTime.UtcNow;

    public PodLinkEngine(AppSettings settings)
    {
        _settings = settings;
        _scanner.Updated += s => Post(() => OnPodsUpdated(s));
        _scanner.PodsLost += () => Post(OnPodsLost);
        _scanner.RawReceived += (m, a, r) =>
        {
            if (Log.Verbose) Log.Debug($"ADV {a:X12} {r}dBm {Convert.ToHexString(m.Raw, 0, 11)}");
        };
    }

    public AppSettings Settings => _settings;

    public event Action<EngineView>? StateChanged;
    public event Action? PopupRequested;
    public event Action? PopupDismissRequested;
    public event Action<ToastRequest>? ToastRequested;

    public void Start()
    {
        SystemEvents.SessionSwitch += OnSessionSwitch;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _ = Task.Run(RunLoopAsync);
        Post(() =>
        {
            // 上次在连接过程中异常退出：把临时静音的扬声器恢复
            if (_settings.PendingUnmuteEndpoint is { } spk)
            {
                _audio.SetMute(spk, false);
                _settings.PendingUnmuteEndpoint = null;
                _settings.Save();
                Log.Info("已恢复上次连接中被临时静音的扬声器");
            }
            Discover();
            return Task.CompletedTask;
        });
        _scanner.Start();
        _timer = new Timer(_ => Post(TickAsync), null, 500, 500);
    }

    public void ConnectNow() => Post(() => { _manualHold = false; _takenOver = false; Connect(ConnectReason.Manual); return Task.CompletedTask; });

    public void DisconnectNow() => Post(() => { _manualHold = true; Disconnect("手动断开"); return Task.CompletedTask; });

    /// <summary>快捷键：已连接（或连接中）则断开，否则连接。</summary>
    public void ToggleNow() => Post(() =>
    {
        if (_link is PcLinkState.Connected or PcLinkState.Connecting)
        {
            _manualHold = true;
            Disconnect("快捷键");
            ToastRequested?.Invoke(new ToastRequest(_device?.Name ?? "AirPods", "已从此电脑断开"));
        }
        else
        {
            _manualHold = false;
            _takenOver = false;
            Connect(ConnectReason.Manual);
        }
        return Task.CompletedTask;
    });

    /// <summary>生成诊断报告文本（在引擎线程上采集）。</summary>
    public Task<string> BuildDiagnosticsAsync()
    {
        var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(async () =>
        {
            try
            {
                if (_device is null) Discover();
                tcs.SetResult(await DiagnosticReport.BuildAsync(_audio, _device, _pods, _link, _history.ToList()));
            }
            catch (Exception ex) { tcs.SetException(ex); }
        });
        return tcs.Task;
    }

    public void NotifyPopupClosed() => Post(() => { _popupOpen = false; return Task.CompletedTask; });

    public void ApplySettings() => Post(() =>
    {
        _settings.Save();
        Log.Verbose = _settings.VerboseLog;
        _lastDiscovery = DateTime.MinValue;
        return Task.CompletedTask;
    });

    public void Refresh() => Post(() => { BluetoothDeviceResolver.ClearCache(); Discover(); return Task.CompletedTask; });

    private void Post(Func<Task> work) => _queue.Writer.TryWrite(work);

    private async Task RunLoopAsync()
    {
        await foreach (var work in _queue.Reader.ReadAllAsync(_cts.Token).ConfigureAwait(false))
        {
            try { await work().ConfigureAwait(false); }
            catch (Exception ex) { Log.Error("引擎处理异常", ex); }
        }
    }

    // ———————————————— 设备发现与连接状态 ————————————————

    private void Discover()
    {
        _lastDiscovery = DateTime.UtcNow;
        var devices = _audio.DiscoverAppleDevices();
        var chosen = devices.FirstOrDefault(d => d.Address == _settings.DeviceAddress) ?? devices.FirstOrDefault();
        if (chosen?.Address != _device?.Address || chosen?.Endpoints.Count != _device?.Endpoints.Count)
        {
            Log.Info(chosen is null
                ? "未找到已配对的苹果耳机"
                : $"使用耳机: {chosen.Name} {chosen.AddressText} 型号 0x{chosen.ProductId:X4}，端点 {chosen.Endpoints.Count} 个");
        }
        _device = chosen;
        _scanner.TargetModel = chosen?.ProductId;
        if (chosen is null) SetLink(PcLinkState.NoDevice);
        else PollLink(force: true);
        Publish();
    }

    private void PollLink(bool force = false)
    {
        if (_device is null) return;
        var now = DateTime.UtcNow;
        if (!force && now - _lastLinkPoll < TimeSpan.FromSeconds(1)) return;
        _lastLinkPoll = now;

        bool connected = _audio.IsAudioConnected(_device);
        var prev = _link;
        switch (prev)
        {
            case PcLinkState.Connecting:
                if (connected)
                {
                    Log.Info($"连接耗时 {(now - _linkActionAt).TotalSeconds:F1}s");
                    OnConnected();
                }
                else if (now - _linkActionAt > TimeSpan.FromSeconds(45))
                {
                    Log.Warn("连接超时");
                    AddRecord(null, null, "超时（45 秒未连上）");
                    ReleaseSpeakerGuard(resume: false);
                    _stage = ConnectStage.None;
                    SetLink(PcLinkState.Disconnected);
                    _lastDiscovery = DateTime.MinValue; // 下个周期重新枚举端点
                }
                else
                {
                    // 音频卸载架构下链路建立后会切换到新的 Filter，需要对其补发连接请求
                    _audio.Connect(_device, _connectSent);
                    string eps = string.Join(",", _audio.EndpointStates(_device));
                    if (eps != _lastEpStates)
                    {
                        Log.Info($"  +{(now - _linkActionAt).TotalSeconds:F1}s 端点 [{eps}]（1=可用 8=未插入 4=不存在）");
                        _lastEpStates = eps;
                    }
                    var (offload, capture) = _audio.ConnectProgress(_device);
                    var stage = capture ? ConnectStage.Mic : offload ? ConnectStage.Audio : ConnectStage.Link;
                    if (stage > _stage) { _stage = stage; Publish(); }
                }
                break;
            case PcLinkState.Disconnecting:
                if (!connected)
                {
                    SetLink(PcLinkState.Disconnected);
                    _weInitiatedDisconnect = false;
                    RestoreDefaults();
                }
                else if (now - _linkActionAt > TimeSpan.FromSeconds(8)) SetLink(PcLinkState.Connected);
                break;
            case PcLinkState.Connected:
                if (!connected) OnDisconnected();
                else { TrySetMicDefault(); TryChime(); }
                break;
            default:
                if (connected) OnConnected();
                else SetLink(PcLinkState.Disconnected);
                break;
        }
    }

    private void OnConnected()
    {
        bool wasConnecting = _link == PcLinkState.Connecting;
        _stage = ConnectStage.None;
        SetLink(PcLinkState.Connected);
        _takenOver = false;
        Log.Info("耳机已连接到本机");
        if (wasConnecting)
        {
            _attemptSeconds = (DateTime.UtcNow - _linkActionAt).TotalSeconds;
            if (_attemptSeconds > 20 && !_warnedSlow)
            {
                _warnedSlow = true;
                int secs = (int)_attemptSeconds;
                // 稍后再提示，避免盖掉"已连接"胶囊
                _ = Task.Delay(4000).ContinueWith(_ => ToastRequested?.Invoke(new ToastRequest(
                    $"这次连接用了 {secs} 秒", "通常是蓝牙驱动的问题，可以查看诊断建议", ToastAction.Diagnose, "诊断")));
            }
        }
        ApplyDefaults(trackAttempt: wasConnecting);
        ReleaseSpeakerGuard(resume: true);
        if (!wasConnecting) Log.Info("（非本程序发起的连接）");
        else if (_settings.ConnectChime)
        {
            // 开盖预连接时耳机可能还在盒里：等戴上再响
            _chimeUntil = DateTime.UtcNow + TimeSpan.FromMinutes(2);
            TryChime();
        }
    }

    private bool _attemptPending;

    private void AddRecord(double? seconds, bool? micReady, string result)
    {
        _attemptPending = false;
        _history.Add(new ConnectRecord(_attemptAt, _attemptReason, seconds, micReady, result));
        if (_history.Count > 10) _history.RemoveAt(0);
    }

    // ———————————————— 电量提醒 ————————————————

    /// <summary>连接到本机且戴着时，戴着的耳机电量降到 20% / 10% 各提醒一次；回升到 30% 以上后重置。</summary>
    private void CheckBattery(PodsSnapshot s)
    {
        if (_link != PcLinkState.Connected) return;
        var worn = new List<(string Side, int Level)>();
        if (s.LeftInEar && s.LeftBattery is int l && !s.LeftCharging) worn.Add(("左", l));
        if (s.RightInEar && s.RightBattery is int r && !s.RightCharging) worn.Add(("右", r));
        if (worn.Count == 0) return;
        int min = worn.Min(x => x.Level);
        if (min >= 30) { _lowNotified = 100; return; }
        int tier = min <= 10 ? 10 : min <= 20 ? 20 : 100;
        if (tier >= _lowNotified) return;
        _lowNotified = tier;
        Log.Info($"耳机电量低：{string.Join(" ", worn.Select(x => $"{x.Side}{x.Level}%"))}");
        string detail = worn.Count == 2 && worn[0].Level != worn[1].Level
            ? $"左 {worn[0].Level}% · 右 {worn[1].Level}%"
            : $"剩余 {min}%";
        ToastRequested?.Invoke(new ToastRequest(
            tier == 10 ? "耳机电量即将耗尽" : "耳机电量低",
            $"{detail}，请及时放回充电盒充电", Side: $"{min}%", Warning: true));
    }

    // ———————————————— 默认设备 ————————————————

    private bool IsOurEndpoint(string? id) =>
        id is not null && _device is not null && _device.Endpoints.Any(e => string.Equals(e.EndpointId, id, StringComparison.OrdinalIgnoreCase));

    /// <summary>连接后把播放（以及可选的麦克风/通话）默认设备切到耳机，并记下原设备以便断开后恢复。</summary>
    private void ApplyDefaults(bool trackAttempt)
    {
        _attemptPending = trackAttempt;
        if (_device is null) return;
        if (_settings.SetAsDefaultOutput && _audio.GetActiveRenderEndpointId(_device) is { } ep)
        {
            AudioRole[] roles = _settings.SetAsDefaultMic
                ? [AudioRole.Console, AudioRole.Multimedia, AudioRole.Communications]
                : [AudioRole.Console, AudioRole.Multimedia];
            SwitchDefault(render: true, ep, roles, "播放");
        }
        // 麦克风端点通常比播放端点晚几秒就绪，之后在轮询中检查（同时用于诊断）
        _micUntil = DateTime.UtcNow + TimeSpan.FromSeconds(40);
        TrySetMicDefault();
    }

    private void TrySetMicDefault()
    {
        if (_micUntil is not { } until || _device is null) return;
        if (_audio.GetActiveEndpointId(_device, render: false) is { } mic)
        {
            _micUntil = null;
            if (_attemptPending) AddRecord(_attemptSeconds, true, "已连接");
            if (_settings.SetAsDefaultMic)
                SwitchDefault(render: false, mic, [AudioRole.Console, AudioRole.Multimedia, AudioRole.Communications], "麦克风");
        }
        else if (DateTime.UtcNow > until)
        {
            _micUntil = null;
            if (_attemptPending) AddRecord(_attemptSeconds, false, "已连接，但麦克风未出现");
            Log.Warn("耳机麦克风未就绪（可能需要更新蓝牙/音频驱动）");
            if (!_warnedMic)
            {
                _warnedMic = true;
                ToastRequested?.Invoke(new ToastRequest("没有检测到耳机麦克风", "通话和会议将无法使用耳机收音",
                    ToastAction.Diagnose, "诊断"));
            }
        }
    }

    private void SwitchDefault(bool render, string endpointId, AudioRole[] roles, string label)
    {
        var changed = new List<AudioRole>();
        foreach (var role in roles)
        {
            var current = _audio.GetDefaultEndpointId(render, role);
            if (string.Equals(current, endpointId, StringComparison.OrdinalIgnoreCase)) continue;
            if (current is not null && !IsOurEndpoint(current)) _savedDefaults.TryAdd((render, role), current);
            changed.Add(role);
        }
        if (changed.Count == 0) return;
        bool ok = _audio.SetDefaultEndpoint(endpointId, changed.ToArray());
        Log.Info($"设为默认{label}设备（{string.Join("/", changed)}）: {ok}");
    }

    /// <summary>断开后把默认设备恢复为连接前的设备（仍然可用的才恢复）。</summary>
    private void RestoreDefaults()
    {
        if (_attemptPending) AddRecord(_attemptSeconds, null, "已连接，麦克风就绪前断开");
        _micUntil = null;
        _chimeUntil = null;
        if (_savedDefaults.Count == 0) return;
        foreach (var group in _savedDefaults.GroupBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
        {
            if (!_audio.IsEndpointActive(group.Key)) continue;
            var roles = group.Where(kv => !string.Equals(_audio.GetDefaultEndpointId(kv.Key.Render, kv.Key.Role), group.Key, StringComparison.OrdinalIgnoreCase))
                             .Select(kv => kv.Key.Role).ToArray();
            if (roles.Length > 0)
                Log.Info($"恢复原默认{(group.First().Key.Render ? "播放" : "麦克风")}设备（{string.Join("/", roles)}）: {_audio.SetDefaultEndpoint(group.Key, roles)}");
        }
        _savedDefaults.Clear();
    }

    // ———————————————— 防外放 / 提示音 ————————————————

    /// <summary>连接过程中：暂停电脑上正在播放的媒体并临时静音扬声器，避免声音在切到耳机前外放。</summary>
    private async Task GuardSpeakersAsync()
    {
        if (!_settings.PreventSpeakerLeak || _link != PcLinkState.Connecting || _guarded) return;
        _guarded = true;
        if (await _switchMedia.PauseAllAsync()) Log.Info("连接中：已暂停电脑播放，连上后恢复");
        var speaker = _audio.GetDefaultRenderId();
        if (speaker is not null && !IsOurEndpoint(speaker) && _audio.GetMute(speaker) == false && _audio.SetMute(speaker, true))
        {
            _mutedSpeaker = speaker;
            _settings.PendingUnmuteEndpoint = speaker;
            _settings.Save();
            Log.Info("连接中：已临时静音扬声器");
        }
    }

    private void ReleaseSpeakerGuard(bool resume)
    {
        if (!_guarded) return;
        _guarded = false;
        if (_mutedSpeaker is { } speaker)
        {
            _audio.SetMute(speaker, false);
            _mutedSpeaker = null;
            _settings.PendingUnmuteEndpoint = null;
            _settings.Save();
            Log.Info("已取消扬声器临时静音");
        }
        // 只有默认输出已经是耳机时才恢复播放，否则会从扬声器外放
        if (resume && _switchMedia.HasPaused && IsOurEndpoint(_audio.GetDefaultRenderId()))
            _ = Task.Delay(1200).ContinueWith(_ => Post(_switchMedia.ResumeAsync));
        else
            _switchMedia.Forget();
    }

    private void TryChime()
    {
        if (_chimeUntil is not { } until) return;
        if (DateTime.UtcNow > until || _link != PcLinkState.Connected) { _chimeUntil = null; return; }
        if (_pods is not { AnyInEar: true }) return;
        _chimeUntil = null;
        if (!IsOurEndpoint(_audio.GetDefaultRenderId())) return; // 默认输出不是耳机时不响，免得从扬声器出声
        Log.Info("播放连接提示音");
        Chime.Play();
    }

    private void OnDisconnected()
    {
        SetLink(PcLinkState.Disconnected);
        _media.Forget();
        RestoreDefaults();
        if (_settings.PreventSpeakerLeak)
        {
            Post(async () =>
            {
                if (await _media.PauseAllAsync(remember: false)) Log.Info("耳机已断开：已暂停电脑播放（防外放）");
            });
        }
        bool podsWorn = _pods is not null && _pods.AnyInEar && DateTime.UtcNow - _pods.Timestamp < TimeSpan.FromSeconds(10);
        if (!_weInitiatedDisconnect && podsWorn)
        {
            _takenOver = true;
            _takenOverAt = DateTime.UtcNow;
            Log.Info("耳机仍戴着却断开了：判定为被其他设备接管");
            ToastRequested?.Invoke(new ToastRequest("耳机已切换到其他设备", _device?.Name ?? "AirPods",
                ToastAction.Connect, "连接到此电脑"));
        }
        else
        {
            Log.Info("耳机已与本机断开");
        }
        _weInitiatedDisconnect = false;
    }

    private void SetLink(PcLinkState s)
    {
        if (_link == s) return;
        _link = s;
        Publish();
    }

    private void Connect(ConnectReason reason)
    {
        if (_device is null) { Log.Warn("没有可连接的耳机"); return; }
        if (_link is PcLinkState.Connected or PcLinkState.Connecting) return;
        Log.Info($"发起连接（原因: {reason}）");
        _stage = ConnectStage.Link;
        SetLink(PcLinkState.Connecting);
        _linkActionAt = DateTime.UtcNow;
        _attemptAt = DateTime.Now;
        _attemptReason = reason.ToString();
        _attemptSeconds = null;
        _connectSent.Clear();
        _lastEpStates = "";
        // 开盖预连接时耳机还在盒里，不打断电脑上的播放；戴上时再处理
        if (reason != ConnectReason.LidOpen) Post(GuardSpeakersAsync);
        if (!_audio.Connect(_device, _connectSent))
        {
            Log.Warn("KS 连接请求未被驱动接受");
            AddRecord(null, null, "驱动未接受连接请求");
            _stage = ConnectStage.None;
            SetLink(PcLinkState.Disconnected);
            if (reason == ConnectReason.Manual)
                ToastRequested?.Invoke(new ToastRequest("连接失败", "蓝牙音频驱动未接受连接请求，请查看日志"));
        }
    }

    private void Disconnect(string why)
    {
        if (_device is null || _link is not (PcLinkState.Connected or PcLinkState.Connecting)) return;
        Log.Info($"断开连接（{why}）");
        if (_link == PcLinkState.Connecting)
        {
            ReleaseSpeakerGuard(resume: false);
            _stage = ConnectStage.None;
        }
        _weInitiatedDisconnect = true;
        SetLink(PcLinkState.Disconnecting);
        _linkActionAt = DateTime.UtcNow;
        var device = _device;
        // 先暂停电脑上的播放再断开，避免声音转到扬声器外放
        Post(async () =>
        {
            if (_settings.PreventSpeakerLeak && await _media.PauseAllAsync(remember: false))
                Log.Info("断开前已暂停电脑播放（防外放）");
            _audio.Disconnect(device);
        });
    }

    // ———————————————— 广播事件 ————————————————

    private async Task OnPodsUpdated(PodsSnapshot s)
    {
        var prev = _pods;
        _pods = s;
        if (prev is null || prev.StateKey != s.StateKey)
        {
            // 明文状态每次变化都记录，便于按实测校准各状态位
            Log.Info($"广播状态 {s.StateKey} | 耳(L/R)={B(s.LeftInEar)}/{B(s.RightInEar)} 盒(L/R)={B(s.LeftInCase)}/{B(s.RightInCase)} " +
                     $"盖={(s.LidOpen ? "开" : "合")} 电量 L{s.LeftBattery} R{s.RightBattery} C{s.CaseBattery} 对端={s.LinkState} RSSI={s.Rssi}");
        }

        // 开盖检测：盒中有耳机且开盖，并且之前是合盖或耳机刚出现
        bool appeared = prev is null || s.Timestamp - prev.Timestamp > TimeSpan.FromSeconds(6);
        bool lidJustOpened = s.AnyInCase && s.LidOpen && (appeared || !prev!.LidOpen);
        if (lidJustOpened) OnLidOpened(s);
        else if (_popupOpen && s.AnyInCase && !s.LidOpen)
        {
            _popupOpen = false;
            PopupDismissRequested?.Invoke();
        }

        HandleReturnToCase(s);
        CheckBattery(s);
        await HandleEarChangeAsync(s);
        Publish();
    }

    private static string B(bool b) => b ? "Y" : "n";

    /// <summary>两只耳机都放回充电盒时提示一次（需连续两条广播确认，过滤抖动）。</summary>
    private void HandleReturnToCase(PodsSnapshot s)
    {
        bool both = s.LeftInCase && s.RightInCase && !s.AnyInEar;
        if (both != _caseCandidate) { _caseCandidate = both; return; }
        if (_bothInCase == both) return;
        bool? old = _bothInCase;
        _bothInCase = both;
        if (old != false || !both) return; // 只在"曾经不在盒中 → 都放回"时提示

        Log.Info("两只耳机已放回充电盒");
        string pods = (s.LeftBattery, s.RightBattery) switch
        {
            (int l, int r) when l == r => $"耳机 {l}%",
            (int l, int r) => $"左 {l}% · 右 {r}%",
            _ => "耳机",
        };
        bool charging = s.LeftCharging || s.RightCharging;
        ToastRequested?.Invoke(new ToastRequest("耳机已放回充电盒",
            charging ? $"{pods} · 正在充电" : pods,
            Side: s.CaseBattery is int c ? $"盒 {c}%" : null, Minor: true));
    }

    private void OnLidOpened(PodsSnapshot s)
    {
        Log.Info($"检测到开盖 (RSSI {s.Rssi})");
        if (s.Rssi < _settings.PopupMinRssi) { Log.Info("信号太弱，忽略（可能是别人的耳机）"); return; }
        // 像苹果设备一样在开盖时就开始连接，等戴上时已基本连好
        if (_settings.ConnectOnLidOpen) TryAutoConnect(ConnectReason.LidOpen);
        if (!_settings.ShowLidPopup || _sessionLocked) return;
        if (DateTime.UtcNow - _lastPopupAt < TimeSpan.FromSeconds(3)) return;
        _lastPopupAt = DateTime.UtcNow;
        _popupOpen = true;
        PopupRequested?.Invoke();
    }

    private Task OnPodsLost()
    {
        _pods = null;
        _earCommitted = _earCandidate = -1;
        _bothInCase = null;
        _manualHold = false;
        _takenOver = false;
        if (_popupOpen) { _popupOpen = false; PopupDismissRequested?.Invoke(); }
        Publish();
        return Task.CompletedTask;
    }

    private async Task HandleEarChangeAsync(PodsSnapshot s)
    {
        int ear = s.InEarCount;
        if (ear != _earCandidate) { _earCandidate = ear; return; }   // 等下一条广播确认，过滤抖动
        if (ear == _earCommitted) return;
        int old = _earCommitted;
        _earCommitted = ear;
        if (old < 0) return; // 首次获取状态，不触发动作
        Log.Info($"入耳变化 {old} -> {ear}");

        if (ear == 0)
        {
            _manualHold = false;
            _takenOver = false;
        }

        if (ear > old)
        {
            if (old == 0)
            {
                // 开盖预连接尚未完成时戴上：此刻起防外放
                if (_link == PcLinkState.Connecting) await GuardSpeakersAsync();
                else TryAutoConnect(ConnectReason.Wear);
            }
            TryChime();
            if (_link == PcLinkState.Connected && _settings.ResumeOnEarInsert && _media.HasPaused
                && ear >= _earBeforePause && DateTime.UtcNow - (_media.PausedAt ?? DateTime.MinValue) < TimeSpan.FromMinutes(5))
            {
                await _media.ResumeAsync();
            }
        }
        else if (ear < old && _link == PcLinkState.Connected && _settings.PauseOnEarRemoval)
        {
            if (await _media.PauseAllAsync()) _earBeforePause = old;
        }
    }

    private void TryAutoConnect(ConnectReason reason)
    {
        if (_device is null || _link is PcLinkState.Connected or PcLinkState.Connecting) return;
        if (_settings.Mode == ConnectMode.Manual || _sessionLocked || _manualHold) return;
        var pods = _pods;
        if (pods is null) return;
        if (reason != ConnectReason.LidOpen && !pods.AnyInEar) return;
        if (pods.InCallElsewhere) { Log.Info("耳机正在其他设备上通话，不抢占"); return; }
        if (reason == ConnectReason.LidOpen)
        {
            // 开盖预连接：仅当耳机尚未连到其他设备、且用户正在使用电脑
            if (pods.LinkState is not (PodsLinkState.Disconnected or PodsLinkState.Unknown)) return;
            if (_settings.Mode == ConnectMode.Smart && UserPresence.IdleTime >= TimeSpan.FromMinutes(2)) return;
            Connect(reason);
            return;
        }
        if (_takenOver && (reason != ConnectReason.PcAudio || DateTime.UtcNow - _takenOverAt < TimeSpan.FromSeconds(20)))
        {
            Log.Info("耳机刚被其他设备接管，暂不抢回");
            return;
        }

        if (_settings.Mode == ConnectMode.PreferPc) { Connect(reason); return; }

        // 智能模式
        bool userHere = UserPresence.IdleTime < TimeSpan.FromMinutes(2);
        switch (reason)
        {
            case ConnectReason.Wear:
                if (!userHere) { Log.Info("戴上耳机但用户不在电脑前，不连接"); return; }
                if (pods.LinkState == PodsLinkState.Music && !_pcAudioActive)
                {
                    Log.Info("耳机正在其他设备上播放，提示而不抢占");
                    ToastRequested?.Invoke(new ToastRequest("耳机正在其他设备上播放", _device.Name, ToastAction.Connect, "切换到此电脑"));
                    return;
                }
                Connect(reason);
                break;
            case ConnectReason.PcAudio:
                if (_settings.AutoSwitchOnPcAudio && userHere) Connect(reason);
                break;
            default:
                Connect(reason);
                break;
        }
    }

    // ———————————————— 定时任务 ————————————————

    private Task TickAsync()
    {
        var now = DateTime.UtcNow;
        if (_device is null && now - _lastDiscovery > TimeSpan.FromSeconds(15)) Discover();
        else if (now - _lastDiscovery > TimeSpan.FromMinutes(2)) Discover();
        PollLink();
        SampleAudio();
        return Task.CompletedTask;
    }

    /// <summary>电脑是否在持续出声：最近 2.5 秒中 ≥80% 的采样有声音，过滤掉提示音。</summary>
    private void SampleAudio()
    {
        if (_link == PcLinkState.Connected) { _audioSamples.Clear(); _pcAudioActive = false; return; }
        bool sound = _audio.GetDefaultRenderPeak() > 0.002f;
        _audioSamples.Enqueue(sound);
        while (_audioSamples.Count > 5) _audioSamples.Dequeue();
        bool active = _audioSamples.Count == 5 && _audioSamples.Count(x => x) >= 4;
        if (sound) _pcAudioSilentSince = DateTime.UtcNow;
        if (active && !_pcAudioActive)
        {
            _pcAudioActive = true;
            Log.Info("电脑开始播放声音");
            TryAutoConnect(ConnectReason.PcAudio);
            Publish();
        }
        else if (!active && _pcAudioActive && DateTime.UtcNow - _pcAudioSilentSince > TimeSpan.FromSeconds(3))
        {
            _pcAudioActive = false;
            Publish();
        }
    }

    // ———————————————— 系统事件 ————————————————

    private void OnSessionSwitch(object? sender, SessionSwitchEventArgs e)
    {
        switch (e.Reason)
        {
            case SessionSwitchReason.SessionLock:
            case SessionSwitchReason.ConsoleDisconnect:
                Post(() =>
                {
                    _sessionLocked = true;
                    if (_settings.ReleaseOnLock) Disconnect("锁屏，让出耳机");
                    return Task.CompletedTask;
                });
                break;
            case SessionSwitchReason.SessionUnlock:
            case SessionSwitchReason.ConsoleConnect:
                Post(() => { _sessionLocked = false; return Task.CompletedTask; });
                break;
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
        {
            Log.Info("系统唤醒，重启扫描");
            Post(() => { _scanner.Stop(); _scanner.Start(); Discover(); return Task.CompletedTask; });
        }
    }

    private void Publish() => StateChanged?.Invoke(new EngineView(_device, _pods, _link, _pcAudioActive, _stage));

    public void Dispose()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
        _timer?.Dispose();
        if (_mutedSpeaker is { } speaker)
        {
            // 退出时仍处于连接中：恢复扬声器（用新的实例，避免跨线程使用引擎线程上的 COM 对象）
            try { using var a = new BluetoothAudioManager(); a.SetMute(speaker, false); } catch { }
            _settings.PendingUnmuteEndpoint = null;
            _settings.Save();
        }
        _scanner.Dispose();
        _cts.Cancel();
        _audio.Dispose();
    }
}
