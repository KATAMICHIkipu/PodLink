namespace PodLink.Core.Models;

public enum PodsFamily { AirPods, AirPodsPro, AirPodsMax, Beats, Unknown }

public sealed record PodsModelInfo(ushort Id, string Name, PodsFamily Family, bool HasCase = true);

/// <summary>型号 ID 与蓝牙 Device ID PID 一致（例如 AirPods Pro 3 = 0x2027）。</summary>
public static class AirPodsModels
{
    private static readonly Dictionary<ushort, PodsModelInfo> Table = new[]
    {
        new PodsModelInfo(0x2002, "AirPods", PodsFamily.AirPods),
        new PodsModelInfo(0x200F, "AirPods (第二代)", PodsFamily.AirPods),
        new PodsModelInfo(0x2013, "AirPods (第三代)", PodsFamily.AirPods),
        new PodsModelInfo(0x2019, "AirPods 4", PodsFamily.AirPods),
        new PodsModelInfo(0x201B, "AirPods 4 (主动降噪)", PodsFamily.AirPods),
        new PodsModelInfo(0x200E, "AirPods Pro", PodsFamily.AirPodsPro),
        new PodsModelInfo(0x2014, "AirPods Pro (第二代)", PodsFamily.AirPodsPro),
        new PodsModelInfo(0x2024, "AirPods Pro (第二代, USB-C)", PodsFamily.AirPodsPro),
        new PodsModelInfo(0x2027, "AirPods Pro 3", PodsFamily.AirPodsPro),
        new PodsModelInfo(0x200A, "AirPods Max", PodsFamily.AirPodsMax, HasCase: false),
        new PodsModelInfo(0x201F, "AirPods Max (USB-C)", PodsFamily.AirPodsMax, HasCase: false),
    }.ToDictionary(m => m.Id);

    public static PodsModelInfo Get(ushort id) =>
        Table.TryGetValue(id, out var m) ? m : new PodsModelInfo(id, $"Apple 耳机 (0x{id:X4})", PodsFamily.Unknown);

    public static bool IsKnown(ushort id) => Table.ContainsKey(id);
}
