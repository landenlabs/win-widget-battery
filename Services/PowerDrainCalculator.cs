// Copyright (c) 2026
using System.Globalization;

namespace WinWidgetBattery.Services;

/// <summary>One raw sample. Null means the value is not available on this PC or right now.</summary>
public readonly record struct DrainSample(
    double Seconds, bool OnBattery, double? DrainWatts, double? CpuWatts,
    int? BrightnessPercent = null);

/// <summary>What the widget shows: one compact line plus a tooltip with the breakdown.</summary>
public sealed record DrainReading(string Text, string ToolTip);

/// <summary>
/// Turns raw power samples into the "Drain 9.2 W (cpu 61%)" line. Pure logic, unit tested.
/// The battery and the CPU meter update at different rates, so both are averaged over the same window.
/// </summary>
public sealed class PowerDrainCalculator
{
    public const double WindowSeconds = 60;
    /// <summary>A longer gap means the PC slept (or sampling stalled); older samples no longer apply.</summary>
    public const double MaxGapSeconds = 30;
    /// <summary>The named component only changes when the other one leads by this many points.</summary>
    public const double SwitchMarginPercent = 5;

    private readonly Queue<DrainSample> _window = new();
    private DrainSample? _last;
    private bool? _cpuOnTop;

    public DrainReading Add(DrainSample sample)
    {
        if (_last is { } last &&
            (last.OnBattery != sample.OnBattery || sample.Seconds - last.Seconds > MaxGapSeconds))
        {
            _window.Clear();
            _cpuOnTop = null;
        }
        _last = sample;
        _window.Enqueue(sample);
        while (sample.Seconds - _window.Peek().Seconds > WindowSeconds)
            _window.Dequeue();

        double? cpu = Average(s => s.CpuWatts);
        double? drain = sample.OnBattery ? Average(s => s.DrainWatts) : null;

        var details = new List<string>();
        string text;
        if (drain is not > 0)
        {
            text = cpu is { } c ? $"CPU {Watts(c)}"
                 : sample.OnBattery ? "Drain: unknown"
                 : "Drain: on AC power";
            details.Add(sample.OnBattery ? "Battery drain rate not available" : "On AC power: no battery drain to measure");
        }
        else if (cpu is not { } cpuWatts)
        {
            text = $"Drain {Watts(drain.Value)}";
            details.Add("No CPU energy meter on this PC");
        }
        else
        {
            double cpuPercent = Math.Clamp(cpuWatts / drain.Value * 100, 0, 100);
            double lead = cpuPercent - (100 - cpuPercent);
            _cpuOnTop = _cpuOnTop switch
            {
                true  => lead > -SwitchMarginPercent,
                false => lead > SwitchMarginPercent,
                null  => lead >= 0
            };

            // Screen, Wi-Fi, SSD and any discrete GPU have no usable meter, so they are all "other".
            string top = _cpuOnTop.Value ? $"cpu {Percent(cpuPercent)}" : $"other {Percent(100 - cpuPercent)}";
            text = $"Drain {Watts(drain.Value)} ({top})";
            details.Add($"CPU {Watts(cpuWatts)}");
            details.Add($"Other {Watts(Math.Max(0, drain.Value - cpuWatts))}");
        }

        if (sample.BrightnessPercent is { } b) details.Add($"Screen brightness {b}%");
        details.Add($"{WindowSeconds:0} s average");
        return new DrainReading(text, string.Join(" · ", details));
    }

    /// <summary>
    /// Picks the energy-meter channels that together cover the CPU: the package channels on Intel/AMD
    /// (cores, integrated graphics and so on are already inside them), else the CPU rail(s).
    /// </summary>
    public static string[] SelectCpuChannels(IEnumerable<string> channels)
    {
        var all = channels.ToArray();
        var packages = all.Where(n => n.StartsWith("RAPL_", StringComparison.OrdinalIgnoreCase)
                                   && n.EndsWith("_PKG", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (packages.Length > 0) return packages;

        var exact = all.Where(n => n.Equals("CPU", StringComparison.OrdinalIgnoreCase)).ToArray();
        return exact.Length > 0
            ? exact
            : all.Where(n => n.StartsWith("CPU_", StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private double? Average(Func<DrainSample, double?> value) => _window.Select(value).Average();

    private static string Watts(double w) =>
        w.ToString(w < 9.95 ? "0.0" : "0", CultureInfo.InvariantCulture) + " W";

    private static string Percent(double p) => p.ToString("0", CultureInfo.InvariantCulture) + "%";
}
