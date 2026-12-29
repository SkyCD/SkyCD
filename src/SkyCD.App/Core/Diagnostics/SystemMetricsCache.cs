using System;
using System.Threading;
using SkyCD.Diagnostics.SystemMetrics;

namespace SkyCD.Core.Diagnostics;

internal static class SystemMetricsCache
{
    private static CpuLoadChangedEventArgs? latestCpuLoad;
    private static MemoryUsageChangedEventArgs? latestMemoryUsage;

    internal static SystemMetricsSource Metrics { get; } = new(TimeSpan.FromSeconds(1));

    static SystemMetricsCache()
    {
        Metrics.CpuLoadChanged += (_, e) => Volatile.Write(ref latestCpuLoad, e);
        Metrics.MemoryUsageChanged += (_, e) => Volatile.Write(ref latestMemoryUsage, e);
    }

    internal static double? ReadCpuLoad() => Volatile.Read(ref latestCpuLoad)?.Fraction;

    internal static MemoryUsageChangedEventArgs? ReadMemoryUsage() => Volatile.Read(ref latestMemoryUsage);
}
