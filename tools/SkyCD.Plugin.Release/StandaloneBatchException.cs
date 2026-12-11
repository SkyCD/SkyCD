namespace SkyCD.Plugin.Release;

internal sealed class StandaloneBatchException(string detail)
    : Exception($"Standalone plugin batch failed. {detail}");
