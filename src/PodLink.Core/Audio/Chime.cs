using System.Media;
using PodLink.Core.Diagnostics;

namespace PodLink.Core.Audio;

/// <summary>连接成功提示音：两个上行的柔和音符，在内存中合成，播放到默认设备。</summary>
public static class Chime
{
    private static readonly Lazy<byte[]> Wave = new(Build);

    /// <summary>异步播放，不阻塞调用线程。</summary>
    public static void Play()
    {
        _ = Task.Run(() =>
        {
            try
            {
                using var ms = new MemoryStream(Wave.Value);
                using var player = new SoundPlayer(ms);
                player.PlaySync();
            }
            catch (Exception ex) { Log.Warn($"播放提示音失败: {ex.Message}"); }
        });
    }

    private static byte[] Build()
    {
        const int rate = 48000;
        // 蓝牙音频流刚启动时开头会被吞掉一小段，先垫 350ms 静音
        const double lead = 0.35, total = lead + 0.75;
        int n = (int)(rate * total);
        var samples = new short[n];
        (double freq, double start)[] notes = [(1046.5, 0.0), (1568.0, 0.12)];
        for (int i = 0; i < n; i++)
        {
            double t = i / (double)rate - lead;
            if (t < 0) continue;
            double v = 0;
            foreach (var (f, s) in notes)
            {
                double u = t - s;
                if (u < 0) continue;
                double attack = Math.Min(1, u / 0.008);
                double env = attack * Math.Exp(-u * 7.5);
                // 基音 + 少量二次谐波，听感更像"叮"而不是纯正弦
                v += env * (Math.Sin(2 * Math.PI * f * u) + 0.18 * Math.Sin(4 * Math.PI * f * u));
            }
            samples[i] = (short)Math.Clamp(v * 0.16 * short.MaxValue, short.MinValue, short.MaxValue);
        }

        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        int dataLen = n * 2;
        w.Write("RIFF"u8); w.Write(36 + dataLen); w.Write("WAVE"u8);
        w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write("data"u8); w.Write(dataLen);
        foreach (var s in samples) w.Write(s);
        w.Flush();
        return ms.ToArray();
    }
}
