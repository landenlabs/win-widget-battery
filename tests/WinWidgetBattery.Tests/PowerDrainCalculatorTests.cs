// Copyright (c) 2026
using WinWidgetBattery.Services;
using Xunit;

namespace WinWidgetBattery.Tests;

public class PowerDrainCalculatorTests
{
    private static DrainSample Battery(double t, double? drain, double? cpu) => new(t, true, drain, cpu);

    [Theory]
    [InlineData(9.2, 5.6, "Drain 9.2 W (cpu 61%)")]
    [InlineData(10.0, 3.5, "Drain 10 W (other 65%)")]
    [InlineData(7.0, 8.9, "Drain 7.0 W (cpu 100%)")]   // meters briefly disagree: never above 100%
    public void ShowsDrainAndLargestPart(double drain, double cpu, string expected) =>
        Assert.Equal(expected, new PowerDrainCalculator().Add(Battery(0, drain, cpu)).Text);

    [Fact]
    public void OtherIsNeverNegative() =>
        Assert.Contains("Other 0.0 W", new PowerDrainCalculator().Add(Battery(0, 7.0, 8.9)).ToolTip);

    [Fact]
    public void WithoutCpuMeterShowsOnlyDrain() =>
        Assert.Equal("Drain 9.2 W", new PowerDrainCalculator().Add(Battery(0, 9.2, null)).Text);

    [Fact]
    public void PluggedInShowsOnlyCpu()
    {
        var calc = new PowerDrainCalculator();
        Assert.Equal("CPU 5.6 W", calc.Add(new DrainSample(0, false, null, 5.6)).Text);
        Assert.Equal("Drain: on AC power", new PowerDrainCalculator().Add(new DrainSample(0, false, null, null)).Text);
    }

    [Fact]
    public void AveragesOverTheWindowAndDropsOldSamples()
    {
        var calc = new PowerDrainCalculator();
        calc.Add(Battery(0, 20, 15));
        Assert.Equal("Drain 15 W (cpu 67%)", calc.Add(Battery(10, 10, 5)).Text);
        DrainReading last = null!;
        for (int t = 20; t <= 80; t += 10) last = calc.Add(Battery(t, 10, 6));
        Assert.Equal("Drain 10 W (cpu 60%)", last.Text);
    }

    [Theory]
    [InlineData(10, false)]   // unplugged
    [InlineData(500, true)]   // resumed from sleep
    public void PowerSourceChangeOrLongGapStartsOver(double nextTime, bool firstOnBattery)
    {
        var calc = new PowerDrainCalculator();
        calc.Add(new DrainSample(0, firstOnBattery, 50, 50));
        Assert.Equal("Drain 10 W (cpu 60%)", calc.Add(Battery(nextTime, 10, 6)).Text);
    }

    [Fact]
    public void NamedPartChangesOnlyWithAClearLead()
    {
        var calc = new PowerDrainCalculator();
        Assert.Contains("cpu 51%", calc.Add(Battery(0, 10, 5.1)).Text);
        // Average 49% / 51%: a 2-point lead is not enough to switch.
        Assert.Contains("cpu 49%", calc.Add(Battery(10, 10, 4.7)).Text);
        Assert.Contains("other", calc.Add(Battery(20, 10, 3.0)).Text);
    }

    [Fact]
    public void ToolTipHasBreakdownAndBrightness() =>
        Assert.Equal("CPU 5.6 W · Other 3.6 W · Screen brightness 21% · 60 s average",
            new PowerDrainCalculator().Add(new DrainSample(0, true, 9.2, 5.6, 21)).ToolTip);

    [Fact]
    public void SelectsCpuChannelsWithoutDoubleCounting()
    {
        Assert.Equal(["RAPL_Package0_PKG"], PowerDrainCalculator.SelectCpuChannels(
            ["RAPL_Package0_DRAM", "RAPL_Package0_PKG", "RAPL_Package0_PP0", "RAPL_Package0_PP1", "_Total"]));
        Assert.Equal(["CPU"], PowerDrainCalculator.SelectCpuChannels(["CPU", "CPU_BIG", "GPU"]));
        Assert.Equal(["CPU_0", "CPU_1"], PowerDrainCalculator.SelectCpuChannels(["CPU_0", "CPU_1", "GPU"]));
        Assert.Empty(PowerDrainCalculator.SelectCpuChannels(["_Total"]));
    }
}
