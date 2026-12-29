// Copyright (c) 2026
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WinWidgetBattery.Services;

/// <summary>
/// Samples battery drain and CPU power in the background while at least one widget shows the
/// power-drain row. Needs no admin rights or drivers. Start/Stop are ref counted (UI thread only).
/// </summary>
public sealed class PowerDrainService
{
    private static readonly TimeSpan FirstSampleDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan SampleInterval = TimeSpan.FromSeconds(10);

    private int _refCount;
    private CancellationTokenSource? _cts;
    private volatile DrainReading? _current;

    /// <summary>Latest reading, or null until the first sample is in.</summary>
    public DrainReading? Current => _current;

    public void Start()
    {
        if (++_refCount != 1) return;
        _current = null;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        // Setting up the performance counters can take seconds, so everything runs off the UI thread.
        _ = Task.Run(() => RunAsync(token));
    }

    public void Stop()
    {
        if (_refCount == 0 || --_refCount != 0) return;
        _cts?.Cancel();
        _cts = null;
    }

    // Each run owns its sensors and averages, so a quick stop/start can't share state between runs.
    private async Task RunAsync(CancellationToken token)
    {
        try
        {
            using var sensors = new Sensors();
            var calculator = new PowerDrainCalculator();
            await Task.Delay(FirstSampleDelay, token);
            while (true)
            {
                var reading = calculator.Add(sensors.Read());
                token.ThrowIfCancellationRequested();
                _current = reading;
                await Task.Delay(SampleInterval, token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { Debug.WriteLine($"Power drain sampling stopped: {ex}"); }
    }

    private sealed class Sensors : IDisposable
    {
        private readonly List<PerformanceCounter> _cpuMeters = [];

        public Sensors() => OpenCpuMeters();

        public DrainSample Read()
        {
            bool onBattery = false;
            double? drain = null;
            if (CallNtPowerInformation(SystemBatteryState, IntPtr.Zero, 0, out var battery,
                    Marshal.SizeOf<SYSTEM_BATTERY_STATE>()) == 0)
            {
                onBattery = battery.BatteryPresent != 0 && battery.AcOnLine == 0;
                // Negative = discharging, in mW; int.MinValue = unknown.
                if (onBattery && battery.Rate is < 0 and > int.MinValue)
                    drain = -battery.Rate / 1000.0;
            }
            // TickCount64 includes time asleep, so the calculator sees the gap after a resume.
            return new DrainSample(Environment.TickCount64 / 1000.0, onBattery, drain,
                ReadCpuWatts(), ReadBrightness(onBattery));
        }

        public void Dispose()
        {
            foreach (var meter in _cpuMeters) meter.Dispose();
        }

        // ── CPU: Windows "Energy Meter" counters (mW) ────────────────────────

        private void OpenCpuMeters()
        {
            const string category = "Energy Meter";
            try
            {
                if (!PerformanceCounterCategory.Exists(category)) return;
                var names = new PerformanceCounterCategory(category).GetInstanceNames();
                foreach (var name in PowerDrainCalculator.SelectCpuChannels(names))
                {
                    var meter = new PerformanceCounter(category, "Power", name, readOnly: true);
                    _cpuMeters.Add(meter);
                    meter.NextValue();   // the first read only sets the baseline
                }
            }
            catch (Exception ex) { Debug.WriteLine($"CPU energy meter unavailable: {ex.Message}"); }
        }

        private double? ReadCpuWatts()
        {
            if (_cpuMeters.Count == 0) return null;
            try
            {
                double watts = _cpuMeters.Sum(m => (double)m.NextValue()) / 1000.0;
                return watts > 0 ? watts : null;   // a running CPU never uses 0 W: the meter isn't reporting
            }
            catch { return null; }
        }

        // ── Built-in screen brightness ───────────────────────────────────────

        private static int? ReadBrightness(bool onBattery)
        {
            using var lcd = CreateFile(@"\\.\LCD", 0, FileShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (lcd.IsInvalid) return null;
            // DISPLAY_BRIGHTNESS: policy, AC level, DC level
            var levels = new byte[3];
            if (!DeviceIoControl(lcd, IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS, IntPtr.Zero, 0,
                    levels, levels.Length, out int returned, IntPtr.Zero) || returned < 3)
                return null;
            int level = onBattery ? levels[2] : levels[1];
            return level <= 100 ? level : null;
        }
    }

    // ── Interop ──────────────────────────────────────────────────────────────

    private const int SystemBatteryState = 5;

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_BATTERY_STATE
    {
        public byte AcOnLine, BatteryPresent, Charging, Discharging;
        public byte Spare1, Spare2, Spare3, Tag;
        public uint MaxCapacity, RemainingCapacity;
        public int Rate;
        public uint EstimatedTime, DefaultAlert1, DefaultAlert2;
    }

    [DllImport("powrprof.dll")]
    private static extern int CallNtPowerInformation(int level, IntPtr input, int inputLength,
        out SYSTEM_BATTERY_STATE output, int outputLength);

    private const uint FileShareReadWrite = 3;
    private const uint OpenExisting = 3;
    private const uint IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS = 0x230498;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
        uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle device, uint code, IntPtr input, int inputSize,
        [Out] byte[] output, int outputSize, out int returned, IntPtr overlapped);
}
