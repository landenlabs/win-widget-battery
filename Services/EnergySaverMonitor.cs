// Copyright (c) 2026
using System.Runtime.InteropServices;

namespace WinWidgetBattery.Services;

/// <summary>
/// Tracks GUID_ENERGY_SAVER_STATUS (Windows 11 24H2+). The older SystemStatusFlag stays 0 while
/// energy saver is in its "standard" mode, so it can't be relied on there.
/// Windows reports the current value on registration and again on every change; nothing is polled.
/// </summary>
public sealed class EnergySaverMonitor : IDisposable
{
    private const int Unknown = -1;

    private readonly DeviceNotifyCallback _callback;   // must outlive the registration
    private IntPtr _registration;
    private volatile int _status = Unknown;            // 0 = off, 1 = standard, 2 = high savings

    /// <summary>Whether energy saver is on in any mode; null when this Windows version doesn't report it.</summary>
    public bool? IsOn => _status == Unknown ? null : _status > 0;

    public EnergySaverMonitor()
    {
        _callback = OnPowerSetting;
        var setting = new Guid("550E8400-E29B-41D4-A716-446655440000");
        var parameters = new DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS { Callback = _callback };
        if (PowerSettingRegisterNotification(ref setting, DEVICE_NOTIFY_CALLBACK, ref parameters, out _registration) != 0)
            _registration = IntPtr.Zero;
    }

    public void Dispose()
    {
        if (_registration == IntPtr.Zero) return;
        PowerSettingUnregisterNotification(_registration);
        _registration = IntPtr.Zero;
    }

    // setting -> POWERBROADCAST_SETTING { GUID PowerSetting; DWORD DataLength; BYTE Data[]; }
    private uint OnPowerSetting(IntPtr context, uint type, IntPtr setting)
    {
        if (type == PBT_POWERSETTINGCHANGE && setting != IntPtr.Zero && Marshal.ReadInt32(setting, 16) >= 4)
            _status = Marshal.ReadInt32(setting, 20);
        return 0;
    }

    private const uint DEVICE_NOTIFY_CALLBACK = 2;
    private const uint PBT_POWERSETTINGCHANGE = 0x8013;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint DeviceNotifyCallback(IntPtr context, uint type, IntPtr setting);

    [StructLayout(LayoutKind.Sequential)]
    private struct DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS
    {
        public DeviceNotifyCallback Callback;
        public IntPtr Context;
    }

    [DllImport("powrprof.dll")]
    private static extern uint PowerSettingRegisterNotification(ref Guid setting, uint flags,
        ref DEVICE_NOTIFY_SUBSCRIBE_PARAMETERS recipient, out IntPtr registration);

    [DllImport("powrprof.dll")]
    private static extern uint PowerSettingUnregisterNotification(IntPtr registration);
}
