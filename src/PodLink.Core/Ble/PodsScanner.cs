using PodLink.Core.Diagnostics;
using PodLink.Core.Models;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Storage.Streams;

namespace PodLink.Core.Ble;

/// <summary>
/// 持续扫描 AirPods 广播，并从附近可能存在的多副耳机中挑出"我的"那一副：
/// 型号与已配对耳机一致、信号最强、最近仍在广播。
/// 广播地址是随机的且会周期性变化，因此不按地址锁定，而按型号 + 信号强度选择。
/// </summary>
public sealed class PodsScanner : IDisposable
{
    private sealed class Candidate
    {
        public required ulong Address;
        public double SmoothedRssi;
        public DateTime LastSeen;
        public required PodsSnapshot Last;
    }

    private readonly object _gate = new();
    private readonly Dictionary<ulong, Candidate> _candidates = new();
    private BluetoothLEAdvertisementWatcher? _watcher;
    private Timer? _restartTimer;
    private bool _running;
    private PodsSnapshot? _current;

    /// <summary>要跟踪的型号（来自已配对的耳机）；为 null 时接受任何已知型号。</summary>
    public ushort? TargetModel { get; set; }

    /// <summary>仅接受信号强于该值的广播（dBm）。</summary>
    public int MinRssi { get; set; } = -88;

    /// <summary>多久没收到广播视为耳机消失（合盖或离开）。</summary>
    public TimeSpan LostTimeout { get; set; } = TimeSpan.FromSeconds(8);

    public event Action<PodsSnapshot>? Updated;
    public event Action<ProximityPairingMessage, ulong, short>? RawReceived;

    public PodsSnapshot? Current { get { lock (_gate) return _current; } }

    public void Start()
    {
        _running = true;
        StartWatcher();
        _restartTimer ??= new Timer(_ => Housekeeping(), null, 2000, 2000);
    }

    public void Stop()
    {
        _running = false;
        _restartTimer?.Dispose();
        _restartTimer = null;
        StopWatcher();
    }

    private void StartWatcher()
    {
        try
        {
            StopWatcher();
            var w = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
            var md = new BluetoothLEManufacturerData { CompanyId = 0x004C };
            w.AdvertisementFilter.Advertisement.ManufacturerData.Add(md);
            w.Received += OnReceived;
            w.Stopped += (_, e) => Log.Warn($"BLE 扫描已停止: {e.Error}");
            w.Start();
            _watcher = w;
            Log.Info($"BLE 扫描已启动: {w.Status}");
        }
        catch (Exception ex)
        {
            Log.Error("启动 BLE 扫描失败", ex);
        }
    }

    private void StopWatcher()
    {
        if (_watcher is null) return;
        try
        {
            _watcher.Received -= OnReceived;
            if (_watcher.Status == BluetoothLEAdvertisementWatcherStatus.Started) _watcher.Stop();
        }
        catch { }
        _watcher = null;
    }

    private void Housekeeping()
    {
        if (!_running) return;
        // 蓝牙被关闭/重启后自动恢复扫描
        var status = _watcher?.Status;
        if (status is null or BluetoothLEAdvertisementWatcherStatus.Aborted or BluetoothLEAdvertisementWatcherStatus.Stopped)
        {
            StartWatcher();
        }

        PodsSnapshot? lost = null;
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            foreach (var key in _candidates.Where(kv => now - kv.Value.LastSeen > TimeSpan.FromSeconds(30)).Select(kv => kv.Key).ToList())
                _candidates.Remove(key);
            if (_current is not null && now - _current.Timestamp > LostTimeout)
            {
                lost = _current;
                _current = null;
            }
        }
        if (lost is not null)
        {
            Log.Info("耳机广播消失（可能已合盖或离开）");
            PodsLost?.Invoke();
        }
    }

    public event Action? PodsLost;

    private void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs e)
    {
        foreach (var md in e.Advertisement.ManufacturerData)
        {
            if (md.CompanyId != 0x004C) continue;
            var buf = new byte[md.Data.Length];
            using (var r = DataReader.FromBuffer(md.Data)) r.ReadBytes(buf);
            var msg = ProximityPairingMessage.TryParse(buf);
            if (msg is null) continue;
            RawReceived?.Invoke(msg, e.BluetoothAddress, e.RawSignalStrengthInDBm);
            Accept(msg, e.BluetoothAddress, e.RawSignalStrengthInDBm);
        }
    }

    private void Accept(ProximityPairingMessage msg, ulong address, short rssi)
    {
        if (TargetModel is ushort target ? msg.ModelId != target : !AirPodsModels.IsKnown(msg.ModelId)) return;
        if (rssi < MinRssi || rssi == -127) return;

        PodsSnapshot? emit = null;
        lock (_gate)
        {
            var now = DateTime.UtcNow;
            var snap = PodsSnapshot.From(msg, address, rssi);
            if (!_candidates.TryGetValue(address, out var c))
            {
                c = new Candidate { Address = address, SmoothedRssi = rssi, Last = snap };
                _candidates[address] = c;
            }
            c.SmoothedRssi = c.SmoothedRssi * 0.7 + rssi * 0.3;
            c.LastSeen = now;
            c.Last = snap;

            // 选出最近 4 秒内信号最强的候选
            var best = _candidates.Values
                .Where(x => now - x.LastSeen < TimeSpan.FromSeconds(4))
                .MaxBy(x => x.SmoothedRssi);
            if (best?.Address != address) return;

            emit = snap.MergeBatteryFrom(_current) with { Rssi = (short)Math.Round(c.SmoothedRssi) };
            _current = emit;
        }
        Updated?.Invoke(emit);
    }

    public void Dispose() => Stop();
}
