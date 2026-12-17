namespace SkyCD.Plugin.Release.Exceptions;

internal sealed class StandaloneBatchException(string detail)
    : Exception($"Standalone plugin batch failed. {detail}");
