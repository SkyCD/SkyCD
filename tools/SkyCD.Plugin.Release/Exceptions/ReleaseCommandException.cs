namespace SkyCD.Plugin.Release.Exceptions;

public sealed class ReleaseCommandException(string executable, int exitCode)
    : Exception($"{executable} failed with exit code {exitCode}.");
