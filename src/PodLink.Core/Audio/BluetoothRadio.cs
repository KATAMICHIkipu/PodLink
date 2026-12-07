using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PodLink.Core.Audio;

/// <summary>
/// 通过本机蓝牙适配器直接断开远端设备（IOCTL_BTH_DISCONNECT_DEVICE）。
/// 作用于协议栈层面，不依赖音频驱动是否实现 KS 断开（Intel 等音频卸载驱动不实现）。
/// </summary>
internal static class BluetoothRadio
{
    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_FIND_RADIO_PARAMS { public uint dwSize; }

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS p, out SafeFileHandle radio);

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    private static extern bool BluetoothFindNextRadio(IntPtr find, out SafeFileHandle radio);

    [DllImport("BluetoothApis.dll", SetLastError = true)]
    private static extern bool BluetoothFindRadioClose(IntPtr find);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, ref ulong inBuf, uint inLen, IntPtr outBuf, uint outLen, out uint returned, IntPtr overlapped);

    // CTL_CODE(FILE_DEVICE_BLUETOOTH=0x41, 0x03, METHOD_BUFFERED, FILE_ANY_ACCESS)
    private const uint IOCTL_BTH_DISCONNECT_DEVICE = 0x0041000C;

    /// <summary>返回 "ok" 或错误描述。</summary>
    public static string Disconnect(ulong address)
    {
        var p = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_FIND_RADIO_PARAMS>() };
        IntPtr find = BluetoothFindFirstRadio(ref p, out var radio);
        if (find == IntPtr.Zero)
        {
            int e = Marshal.GetLastWin32Error();
            return $"未找到蓝牙适配器 {e} ({new Win32Exception(e).Message})";
        }
        string? lastError = null;
        try
        {
            do
            {
                using (radio)
                {
                    ulong addr = address;
                    if (DeviceIoControl(radio, IOCTL_BTH_DISCONNECT_DEVICE, ref addr, 8, IntPtr.Zero, 0, out _, IntPtr.Zero))
                        return "ok";
                    int e = Marshal.GetLastWin32Error();
                    lastError = $"{e} ({new Win32Exception(e).Message})";
                }
            } while (BluetoothFindNextRadio(find, out radio));
        }
        finally { BluetoothFindRadioClose(find); }
        return $"IOCTL 失败 {lastError}";
    }
}
