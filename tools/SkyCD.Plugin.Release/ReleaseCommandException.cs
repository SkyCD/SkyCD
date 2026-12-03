namespace SkyCD.Plugin.Release;

public sealed class ReleaseCommandException(string executable, int exitCode)
    : Exception($"{executable} failed with exit code {exitCode}.");
