// 诊断工具
//   PodLink.Sniffer scan [秒数=60] [日志文件]   打印 AirPods 广播（仅状态变化时）
//   PodLink.Sniffer devices                      列出已配对的苹果音频设备与连接状态
//   PodLink.Sniffer connect|disconnect           对第一副苹果耳机发送 KS 连接/断开
//   PodLink.Sniffer peak                         打印默认播放设备电平 5 秒
using System.Text;
using PodLink.Core.Audio;
using PodLink.Core.Ble;
using PodLink.Core.Models;
using Windows.Devices.Bluetooth.Advertisement;

Console.OutputEncoding = Encoding.UTF8;
PodLink.Core.Diagnostics.Log.EchoToConsole = true;
string cmd = args.Length > 0 ? args[0] : "scan";

switch (cmd)
{
    case "devices":
    {
        using var mgr = new BluetoothAudioManager();
        foreach (var d in mgr.DiscoverAppleDevices())
        {
            Console.WriteLine($"{d.Name}  addr={d.AddressText}  pid=0x{d.ProductId:X4} ({AirPodsModels.Get(d.ProductId).Name})  connected={mgr.IsAudioConnected(d)}");
            foreach (var ep in d.Endpoints)
                Console.WriteLine($"   [{(ep.IsRender ? "out" : "in ")}] {ep.FriendlyName}\n         ep={ep.EndpointId}\n         filter={ep.FilterId}");
        }
        Console.WriteLine($"默认播放设备: {mgr.GetDefaultRenderId()}");
        break;
    }
    case "connect":
    case "disconnect":
    {
        using var mgr = new BluetoothAudioManager();
        var d = mgr.DiscoverAppleDevices().FirstOrDefault();
        if (d is null) { Console.WriteLine("未找到苹果耳机"); break; }
        var sw = System.Diagnostics.Stopwatch.StartNew();
        bool ok = cmd == "connect" ? mgr.Connect(d) : mgr.Disconnect(d);
        Console.WriteLine($"{cmd} -> {ok}");
        for (int i = 0; i < 20; i++)
        {
            await Task.Delay(500);
            Console.WriteLine($"  t={sw.ElapsedMilliseconds}ms connected={mgr.IsAudioConnected(d)}");
        }
        break;
    }
    case "diagks":
    {
        using var mgr = new BluetoothAudioManager();
        foreach (var d in mgr.DiscoverAppleDevices())
            foreach (var line in mgr.DiagnoseKs(d)) Console.WriteLine(line);
        break;
    }
    case "parse":
    {
        foreach (var hex in args.Skip(1))
        {
            var m = ProximityPairingMessage.TryParse(Convert.FromHexString(hex.PadRight(54, '0')))!;
            Console.WriteLine($"{hex[..22]}  ear(L/R)={B(m.LeftInEar)}/{B(m.RightInEar)} case(L/R)={B(m.LeftInCase)}/{B(m.RightInCase)} L={Fmt(m.LeftBattery)} R={Fmt(m.RightBattery)} C={Fmt(m.CaseBattery)} lid={(m.LidOpen ? "open" : "closed")} link={m.LinkState}");
        }
        break;
    }
    case "cycle":
    {
        // 断开 → 重连，逐 0.5 秒记录 ACL 与各端点状态
        using var mgr = new BluetoothAudioManager();
        var d = mgr.DiscoverAppleDevices().First();
        var bt = await Windows.Devices.Bluetooth.BluetoothDevice.FromBluetoothAddressAsync(d.Address);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        void Snap(string tag) => Console.WriteLine($"  {sw.ElapsedMilliseconds,6}ms {tag,-10} acl={bt.ConnectionStatus} audio={mgr.IsAudioConnected(d)} eps=[{string.Join(",", mgr.EndpointStates(d))}]");
        Snap("start");
        if (args.Length < 2 || args[1] != "noDisconnect")
        {
            Console.WriteLine($"disconnect -> {mgr.Disconnect(d)}");
            for (int i = 0; i < 12; i++) { await Task.Delay(500); Snap("after-dc"); }
        }
        var sentFilters = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        Console.WriteLine($"reconnect -> {mgr.Connect(d, sentFilters)}");
        for (int i = 0; i < 150; i++)
        {
            await Task.Delay(500);
            if (i % 2 == 1) mgr.Connect(d, sentFilters); // 对新出现的 Filter 补发
            Snap("after-rc");
            if (mgr.IsAudioConnected(d) && i > 4) { Snap("done"); break; }
        }
        break;
    }
    case "dump":
    {
        using var mgr = new BluetoothAudioManager();
        foreach (var line in mgr.DumpEndpoints()) Console.WriteLine(line);
        break;
    }
    case "peak":
    {
        using var mgr = new BluetoothAudioManager();
        for (int i = 0; i < 20; i++) { Console.WriteLine($"peak={mgr.GetDefaultRenderPeak():F4}"); await Task.Delay(250); }
        break;
    }
    default:
        await Scan(args.Length > 1 && int.TryParse(args[1], out var s) ? s : 60, args.Length > 2 ? args[2] : null);
        break;
}

static async Task Scan(int seconds, string? logPath)
{
    var log = logPath is null ? null : new StreamWriter(logPath, append: true, Encoding.UTF8) { AutoFlush = true };
    var lastKey = new Dictionary<ulong, string>();
    var gate = new object();
    int total = 0, apple07 = 0;

    var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
    watcher.Received += (_, e) =>
    {
        Interlocked.Increment(ref total);
        foreach (var md in e.Advertisement.ManufacturerData)
        {
            if (md.CompanyId != 0x004C) continue;
            var buf = new byte[md.Data.Length];
            using (var r = Windows.Storage.Streams.DataReader.FromBuffer(md.Data)) r.ReadBytes(buf);
            var msg = ProximityPairingMessage.TryParse(buf);
            if (msg is null) continue;
            Interlocked.Increment(ref apple07);
            lock (gate)
            {
                if (lastKey.TryGetValue(e.BluetoothAddress, out var k) && k == msg.StateKey) return;
                lastKey[e.BluetoothAddress] = msg.StateKey;
                string line =
                    $"{DateTime.Now:HH:mm:ss.fff} addr={e.BluetoothAddress:X12} rssi={e.RawSignalStrengthInDBm,4} {AirPodsModels.Get(msg.ModelId).Name}\n" +
                    $"    raw={Convert.ToHexString(msg.Raw)}\n" +
                    $"    status={Convert.ToString(msg.Status, 2).PadLeft(8, '0')} bcastLeft={msg.BroadcasterIsLeft} " +
                    $"L={Fmt(msg.LeftBattery)}{(msg.LeftCharging ? "+" : "")} R={Fmt(msg.RightBattery)}{(msg.RightCharging ? "+" : "")} " +
                    $"Case={Fmt(msg.CaseBattery)}{(msg.CaseCharging ? "+" : "")} ear(L/R)={B(msg.LeftInEar)}/{B(msg.RightInEar)} " +
                    $"case(L/R)={B(msg.LeftInCase)}/{B(msg.RightInCase)} lid=0x{msg.LidByte:X2}({(msg.LidOpen ? "open" : "closed")}) link={msg.LinkState}";
                Console.WriteLine(line);
                log?.WriteLine(line);
            }
        }
    };
    watcher.Start();
    Console.WriteLine($"扫描中 {seconds}s ...");
    await Task.Delay(TimeSpan.FromSeconds(seconds));
    watcher.Stop();
    Console.WriteLine($"结束。共收到广播 {total} 条，其中 AirPods(0x07) {apple07} 条。");
    log?.Dispose();
}

static string Fmt(int? v) => v is null ? "--" : $"{v}%";
static string B(bool b) => b ? "Y" : "n";
