// Copyright (c) 2026
using System.ComponentModel;
using System.Runtime.InteropServices;

namespace WinWidgetBattery.Services;

public enum PowerAction { Shutdown, Sleep, Reboot, UpdateAndShutdown, UpdateAndReboot }

/// <summary>
/// Performs the standard Start-menu power actions. Nothing is forced: apps with unsaved work
/// can still block a shutdown, and it fails if other users are signed in.
/// </summary>
public static class PowerActionService
{
    private const uint SHUTDOWN_RESTART         = 0x004;
    private const uint SHUTDOWN_POWEROFF        = 0x008;
    private const uint SHUTDOWN_INSTALL_UPDATES = 0x040;
    private const uint SHUTDOWN_HYBRID          = 0x200;   // "Fast startup", as the Start menu does

    // SHTDN_REASON_MAJOR_OTHER | SHTDN_REASON_MINOR_OTHER | SHTDN_REASON_FLAG_PLANNED
    private const uint ReasonPlannedOther = 0x80000000;

    private const uint TOKEN_ADJUST_PRIVILEGES = 0x20;
    private const uint TOKEN_QUERY = 0x08;
    private const uint SE_PRIVILEGE_ENABLED = 0x02;

    private const uint WM_SYSCOMMAND = 0x0112;
    private const int SC_MONITORPOWER = 0xF170;
    private const int MonitorOff = 2;
    private static readonly IntPtr HWND_BROADCAST = 0xFFFF;

    // SYSTEM_POWER_CAPABILITIES (winnt.h): 76 bytes; AoAc (Modern Standby) is the BOOLEAN at offset 20.
    private const int PowerCapabilitiesSize = 76;
    private const int AoAcOffset = 20;

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public long Luid;
        public uint Attributes;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode)]
    private static extern int InitiateShutdownW(string? machineName, string? message,
        uint gracePeriod, uint shutdownFlags, uint reason);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValueW(string? systemName, string name, out long luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll,
        ref TOKEN_PRIVILEGES newState, uint length, IntPtr previousState, IntPtr returnLength);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("powrprof.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool SetSuspendState([MarshalAs(UnmanagedType.U1)] bool hibernate,
        [MarshalAs(UnmanagedType.U1)] bool force, [MarshalAs(UnmanagedType.U1)] bool wakeupEventsDisabled);

    [DllImport("powrprof.dll")]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool GetPwrCapabilities([Out] byte[] capabilities);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool PostMessageW(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

    /// <summary>Starts the action. Throws <see cref="Win32Exception"/> if Windows refuses it.</summary>
    public static async Task ExecuteAsync(PowerAction action)
    {
        if (action == PowerAction.Sleep)
        {
            await SleepAsync();
            return;
        }

        uint flags = action switch
        {
            PowerAction.Shutdown          => SHUTDOWN_POWEROFF | SHUTDOWN_HYBRID,
            PowerAction.Reboot            => SHUTDOWN_RESTART,
            PowerAction.UpdateAndShutdown => SHUTDOWN_POWEROFF | SHUTDOWN_INSTALL_UPDATES,
            PowerAction.UpdateAndReboot   => SHUTDOWN_RESTART | SHUTDOWN_INSTALL_UPDATES,
            _ => throw new ArgumentOutOfRangeException(nameof(action))
        };

        EnableShutdownPrivilege();
        int error = InitiateShutdownW(null, null, 0, flags, ReasonPlannedOther);
        if (error != 0)
            throw new Win32Exception(error);
    }

    private static async Task SleepAsync()
    {
        if (IsModernStandby())
        {
            // Modern Standby PCs have no S3 state to suspend to; they sleep when the display turns off.
            // Wait briefly so the tail of the menu click doesn't wake the display again.
            await Task.Delay(500);
            if (!PostMessageW(HWND_BROADCAST, WM_SYSCOMMAND, SC_MONITORPOWER, MonitorOff))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
            return;
        }

        EnableShutdownPrivilege();
        // Blocks until the PC resumes, so keep it off the UI thread.
        await Task.Run(() =>
        {
            if (!SetSuspendState(hibernate: false, force: false, wakeupEventsDisabled: false))
                throw new Win32Exception(Marshal.GetLastPInvokeError());
        });
    }

    private static bool IsModernStandby()
    {
        var caps = new byte[PowerCapabilitiesSize];
        return GetPwrCapabilities(caps) && caps[AoAcOffset] != 0;
    }

    private static void EnableShutdownPrivilege()
    {
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out var token))
            throw new Win32Exception(Marshal.GetLastPInvokeError());
        try
        {
            if (!LookupPrivilegeValueW(null, "SeShutdownPrivilege", out long luid))
                throw new Win32Exception(Marshal.GetLastPInvokeError());

            var privileges = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = SE_PRIVILEGE_ENABLED };
            bool ok = AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero);
            // Succeeds even when the privilege isn't held; the last error (ERROR_NOT_ALL_ASSIGNED) tells.
            int error = Marshal.GetLastPInvokeError();
            if (!ok || error != 0)
                throw new Win32Exception(error);
        }
        finally
        {
            CloseHandle(token);
        }
    }
}
