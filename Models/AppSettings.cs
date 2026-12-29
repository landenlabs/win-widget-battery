// Copyright (c) 2026
using System.Windows.Media;

namespace WinWidgetBattery.Models;

public class BatteryInfo
{
    public bool HasBattery { get; set; } = true;
    public int BatteryPercentage { get; set; }
    public bool IsCharging { get; set; }
    public bool IsEnergySaver { get; set; }
    public string Status { get; set; } = string.Empty;
    public TimeSpan? TimeRemaining { get; set; }

    public SolidColorBrush GetStatusColor()
    {
        if (!HasBattery)
            return new SolidColorBrush(Colors.Gray);
        if (IsCharging)
            return new SolidColorBrush(Colors.LimeGreen);

        return BatteryPercentage switch
        {
            >= 50 => new SolidColorBrush(Colors.LimeGreen),
            >= 20 => new SolidColorBrush(Colors.Yellow),
            _ => new SolidColorBrush(Colors.Red)
        };
    }

    public string GetStatusEmoji()
    {
        if (!HasBattery)
            return "🔌";
        if (IsCharging)
            return "⚡";

        return BatteryPercentage switch
        {
            >= 90 => "🔋",
            >= 70 => "🔋",
            >= 50 => "🔋",
            >= 30 => "🪫",
            _ => "🪫"
        };
    }
}

public class AppSettings
{
    public List<WidgetSettings> Widgets { get; set; } = [];
    public bool AutoStart { get; set; } = false;
}

public class WidgetSettings
{
    public string Id { get; set; } = Guid.NewGuid().ToString();

    /// <summary>Last saved top-left, in screen physical pixels (fallback when the layout has no entry).</summary>
    public int X { get; set; } = 100;
    public int Y { get; set; } = 100;
    public int UpdateInterval { get; set; } = 1000; // milliseconds
    public bool ShowTitle { get; set; } = true;
    public bool ShowBatteryIcon { get; set; } = true;
    public bool ShowPercentage { get; set; } = true;
    public bool ShowColorBar { get; set; } = true;
    public bool ShowStatusText { get; set; } = true;
    public bool ShowTimeRemaining { get; set; } = true;
    public bool ShowIdleCountdown { get; set; } = false;
    public bool ShowPowerDrain { get; set; } = false;
    public bool ShowDeviceBatteries { get; set; } = true;
    public bool EmbedInWallpaper { get; set; } = true;
    public string BackgroundColor { get; set; } = "#1E1E2E";
    public double BackgroundOpacity { get; set; } = 0.80;
    public int FontScalePercent { get; set; } = 100;
    public string BarBackgroundColor { get; set; } = "#454570";

    /// <summary>
    /// Top-left position (screen pixels) per monitor layout.
    /// Key: <see cref="DisplayConfiguration.ConfigurationHash"/> (a "MON:" fingerprint).
    /// </summary>
    public Dictionary<string, DisplayPosition> DisplayPositions { get; set; } = [];
}
