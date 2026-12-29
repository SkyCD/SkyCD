using System;

namespace SkyCD.Presentation.Scanning;

/// <summary>
/// Adaptive worker-count controller for one scan. CPU threshold crossings shrink the pool.
/// Healthy completions, hysteresis, and a cool-down govern recovery.
/// </summary>
public sealed class ScanConcurrencyController
{
    public const int DefaultCompletionsPerStep = 32;
    public const int HysteresisPercent = 10;
    public static readonly TimeSpan DefaultCoolDown = TimeSpan.FromSeconds(2.5);

    private readonly object gate = new();
    private readonly int ceiling;
    private readonly int shrinkThresholdPercent;
    private readonly int suspendThresholdPercent;
    private readonly int completionsPerStep;
    private readonly TimeSpan coolDown;
    private readonly Func<DateTimeOffset> clock;

    private int current;
    private int completionsSinceGrowth;
    private bool allowGrowth = true;
    private DateTimeOffset lastChange;

    public ScanConcurrencyController(
        ScanConcurrencyPlan plan,
        ScanTraversalOptions options,
        Func<DateTimeOffset>? clock = null,
        int completionsPerStep = DefaultCompletionsPerStep,
        TimeSpan? coolDown = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(options);

        ceiling = Math.Max(1, plan.CeilingWorkers);
        current = Math.Clamp(plan.InitialWorkers, 1, ceiling);
        shrinkThresholdPercent = options.GetBoundedLoadShrinkThresholdPercent();
        suspendThresholdPercent = options.GetBoundedLoadSuspendThresholdPercent();
        this.completionsPerStep = Math.Max(1, completionsPerStep);
        this.coolDown = coolDown ?? DefaultCoolDown;
        this.clock = clock ?? (static () => DateTimeOffset.UtcNow);
        lastChange = this.clock() - this.coolDown;
    }

    public int Current
    {
        get
        {
            lock (gate)
            {
                return current;
            }
        }
    }

    public int SourceCeiling => ceiling;

    internal double RecoveryCpuLoadThreshold => Math.Max(0, shrinkThresholdPercent - HysteresisPercent) / 100d;

    /// <summary>
    /// Records finished work; enough healthy completions raise the pool by one worker.
    /// </summary>
    public void RecordCompleted(int count = 1)
    {
        if (count <= 0)
        {
            return;
        }

        lock (gate)
        {
            if (current >= ceiling)
            {
                return;
            }

            completionsSinceGrowth += count;
            if (completionsSinceGrowth < completionsPerStep || InCoolDown())
            {
                return;
            }

            if (!allowGrowth)
            {
                return;
            }

            current = Math.Min(ceiling, current + 1);
            completionsSinceGrowth = 0;
            lastChange = clock();
        }
    }

    /// <summary>
    /// Records an I/O error, timeout or skipped/failed item; the pool halves once per cool-down.
    /// </summary>
    public void RecordBackoff()
    {
        lock (gate)
        {
            completionsSinceGrowth = 0;
            if (current <= 1 || InCoolDown())
            {
                return;
            }

            current = Math.Max(1, current / 2);
            lastChange = clock();
        }
    }

    /// <summary>
    /// Applies a CPU reading at a threshold crossing. Returns true if the worker limit shrank.
    /// </summary>
    public bool ApplyCpuLoad(double usedCpuFraction)
    {
        lock (gate)
        {
            allowGrowth = usedCpuFraction < RecoveryCpuLoadThreshold;
            var budget = ScanConcurrencyResolver.ResolveLoadBudget(
                usedCpuFraction, ceiling, shrinkThresholdPercent, suspendThresholdPercent);
            if (budget >= current)
            {
                return false;
            }

            current = budget;
            completionsSinceGrowth = 0;
            lastChange = clock();
            return true;
        }
    }

    private bool InCoolDown() => clock() - lastChange < coolDown;
}
