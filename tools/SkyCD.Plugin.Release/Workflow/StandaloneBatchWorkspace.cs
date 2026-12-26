namespace SkyCD.Plugin.Release;

internal sealed class StandaloneBatchWorkspace : IDisposable
{
    public string Root { get; } = Directory.CreateTempSubdirectory("skycd-plugin-release-").FullName;

    public void Dispose()
    {
        if (OperatingSystem.IsWindows())
        {
            // Git marks its object files read-only on Windows.
            foreach (var file in new DirectoryInfo(Root).EnumerateFiles("*", SearchOption.AllDirectories))
                file.IsReadOnly = false;
        }

        Directory.Delete(Root, recursive: true);
    }
}
