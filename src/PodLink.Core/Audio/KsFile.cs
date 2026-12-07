using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using PodLink.Core.Audio.Interop;

namespace PodLink.Core.Audio;

/// <summary>直接打开 KS Filter 设备并发送 IOCTL_KS_PROPERTY（不经过 Device Topology COM）。</summary>
internal static class KsFile
{
    private const uint IOCTL_KS_PROPERTY = 0x002F0003;
    private const uint GENERIC_READ = 0x80000000, GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3, FILE_FLAG_OVERLAPPED = 0x40000000;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr sa, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool DeviceIoControl(SafeFileHandle h, uint code, void* inBuf, uint inLen, void* outBuf, uint outLen, out uint returned, NativeOverlapped* overlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern unsafe bool GetOverlappedResult(SafeFileHandle h, NativeOverlapped* overlapped, out uint transferred, bool wait);

    /// <summary>"{2}.\\?\..." 形式的 KS 设备 ID 转为可 CreateFile 的路径。</summary>
    public static string ToPath(string filterId)
    {
        int i = filterId.IndexOf(@"\\?\", StringComparison.Ordinal);
        return i >= 0 ? filterId[i..] : filterId;
    }

    /// <summary>返回 "ok" 或错误描述。</summary>
    public static unsafe string OneShot(string filterId, uint propertyId)
    {
        string path = ToPath(filterId);
        using var h = CreateFile(path, GENERIC_READ | GENERIC_WRITE, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, FILE_FLAG_OVERLAPPED, IntPtr.Zero);
        if (h.IsInvalid)
        {
            int err = Marshal.GetLastWin32Error();
            return $"CreateFile 失败 {err} ({new Win32Exception(err).Message})";
        }
        var prop = new KsProperty { Set = KsConst.PropSetBtAudio, Id = propertyId, Flags = KsConst.TypeGet };
        using var evt = new ManualResetEvent(false);
        var ov = new NativeOverlapped { EventHandle = evt.SafeWaitHandle.DangerousGetHandle() };
        bool ok = DeviceIoControl(h, IOCTL_KS_PROPERTY, &prop, (uint)sizeof(KsProperty), null, 0, out _, &ov);
        if (!ok)
        {
            int err = Marshal.GetLastWin32Error();
            if (err == 997 /* ERROR_IO_PENDING */)
            {
                ok = GetOverlappedResult(h, &ov, out _, true);
                if (!ok) err = Marshal.GetLastWin32Error();
            }
            if (!ok) return $"IOCTL 失败 {err} ({new Win32Exception(err).Message})";
        }
        return "ok";
    }
}
