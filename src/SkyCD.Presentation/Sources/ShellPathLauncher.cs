using System.Diagnostics;

namespace SkyCD.Presentation.Sources;

/// <summary>Hands a resolved path to the desktop shell: a file opens in its application, a folder in the file manager.</summary>
public static class ShellPathLauncher
{
    public static void Open(string path)
    {
        System.ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
    }
}
