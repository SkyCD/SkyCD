using System;
using System.Threading;
using SkyCD.Diagnostics.SystemMetrics;

namespace SkyCD.Core.Diagnostics;

internal sealed class CachedCpuLoadSampler : ICpuLoadSampler
{
    private static CpuLoadChangedEventArgs? latestCpuLoad;
    private static MemoryUsageChangedEventArgs? latestMemoryUsage;

    internal static SystemMetricsSource Metrics { get; } = new(TimeSpan.FromSeconds(1));

    static CachedCpuLoadSampler()
    {
        Metrics.CpuLoadChanged += (_, e) => Volatile.Write(ref latestCpuLoad, e);
        Metrics.MemoryUsageChanged += (_, e) => Volatile.Write(ref latestMemoryUsage, e);
    }

    public double Sample() => ReadCpuLoad() ?? 0;

    internal static double? ReadCpuLoad() => Volatile.Read(ref latestCpuLoad)?.Fraction;

    internal static MemoryUsageChangedEventArgs? ReadMemoryUsage() => Volatile.Read(ref latestMemoryUsage);
}
