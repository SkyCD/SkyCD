namespace SkyCD.Core.Diagnostics;

/// <summary>
/// Samples machine-wide CPU utilization (all processes) as a fraction in <c>0..1</c>.
/// </summary>
public interface ICpuLoadSampler
{
    double Sample();
}
