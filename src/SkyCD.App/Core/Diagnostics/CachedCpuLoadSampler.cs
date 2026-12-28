using System;
using SkyCD.Diagnostics.SystemMetrics;

namespace SkyCD.Core.Diagnostics;

internal sealed class CachedCpuLoadSampler : ICpuLoadSampler
{
    internal static SystemMetricsSource Metrics { get; } = new(TimeSpan.FromSeconds(1));

    public double Sample() => Metrics.LatestCpuLoad?.Fraction ?? 0;
}
