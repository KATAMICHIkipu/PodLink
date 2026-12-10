using System.Text.Json;
using System.Text.Json.Serialization;
using PodLink.Core.Diagnostics;

namespace PodLink.Core.Settings;

public enum ConnectMode
{
    /// <summary>智能：在电脑前戴上耳机、或电脑开始出声时连接；耳机正被其他设备播放/通话时不抢。</summary>
    Smart,
    /// <summary>电脑优先：戴上就连（通话中除外）。</summary>
    PreferPc,
    /// <summary>手动：只弹窗与提示，不自动连接。</summary>
    Manual,
}

public sealed class AppSettings
{
    public ConnectMode Mode { get; set; } = ConnectMode.Smart;
    public bool ShowLidPopup { get; set; } = true;
    /// <summary>
    /// 开盖时就开始连接（耳机未连到其他设备且正在用电脑时）。默认关闭：耳机在盒里时
    /// 免提（麦克风）通道建立不起来，连接反而要 20 多秒且本次没有麦克风，不如戴上再连。
    /// </summary>
    public bool ConnectOnLidOpen { get; set; }
    /// <summary>设置文件格式版本，用于升级时调整旧默认值。</summary>
    public int SettingsVersion { get; set; }
    private const int CurrentVersion = 2;
    public bool PauseOnEarRemoval { get; set; } = true;
    public bool ResumeOnEarInsert { get; set; } = true;
    public bool AutoSwitchOnPcAudio { get; set; } = true;
    public bool ReleaseOnLock { get; set; } = true;
    public bool SetAsDefaultOutput { get; set; } = true;
    /// <summary>连接后把麦克风与通话设备也切到耳机，断开后恢复原设备。</summary>
    public bool SetAsDefaultMic { get; set; } = true;
    /// <summary>防外放：耳机断开时暂停电脑播放；连接过程中暂停并静音扬声器，连上后恢复。</summary>
    public bool PreventSpeakerLeak { get; set; } = true;
    /// <summary>连接成功后（戴着耳机时）在耳机里播放提示音。</summary>
    public bool ConnectChime { get; set; } = true;
    public bool LaunchAtStartup { get; set; }
    /// <summary>全局快捷键（连接/断开）：修饰键位（Alt=1 Ctrl=2 Shift=4 Win=8）与虚拟键码，键码为 0 表示未设置。</summary>
    public int HotkeyModifiers { get; set; }
    public int HotkeyKey { get; set; }
    /// <summary>连接过程中被临时静音的扬声器；程序异常退出后下次启动据此恢复。</summary>
    public string? PendingUnmuteEndpoint { get; set; }
    public int PopupMinRssi { get; set; } = -72;
    /// <summary>用户指定的耳机地址（有多副苹果耳机时）；为空时取第一副。</summary>
    public ulong? DeviceAddress { get; set; }
    public bool VerboseLog { get; set; }

    [JsonIgnore] public string? FilePath { get; private set; }

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static AppSettings Load(string path)
    {
        AppSettings s;
        try
        {
            s = File.Exists(path) ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path), Json) ?? new() : new();
        }
        catch (Exception ex)
        {
            Log.Error("读取设置失败，使用默认值", ex);
            s = new();
        }
        s.FilePath = path;
        if (s.SettingsVersion < CurrentVersion)
        {
            // v2：开盖就连改为默认关闭（旧版本默认开启，已保存的值一并改掉）
            if (s.SettingsVersion < 2 && s.ConnectOnLidOpen)
            {
                s.ConnectOnLidOpen = false;
                Log.Info("设置升级：已关闭「开盖就连」，改为戴上耳机再连接");
            }
            s.SettingsVersion = CurrentVersion;
            s.Save();
        }
        return s;
    }

    public void Save()
    {
        if (FilePath is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch (Exception ex)
        {
            Log.Error("保存设置失败", ex);
        }
    }
}
