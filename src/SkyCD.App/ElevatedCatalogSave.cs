using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace SkyCD.App;

internal static class ElevatedCatalogSave
{
    internal const string Command = "--commit-elevated-catalog-save";

    internal static async Task<bool> CommitAsync(string stagedFile, string destination)
    {
        var executable = Environment.ProcessPath!;
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory
        };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add(typeof(ElevatedCatalogSave).Assembly.Location);
        }

        startInfo.ArgumentList.Add(Command);
        startInfo.ArgumentList.Add(stagedFile);
        startInfo.ArgumentList.Add(destination);

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return false;
            await process.WaitForExitAsync();
            return process.ExitCode == 0;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }

    internal static int Commit(string stagedFile, string destination)
    {
        var directory = Path.GetDirectoryName(destination)!;
        var temporary = Path.Combine(directory, $".skycd-{Guid.NewGuid():N}.tmp");
        var createdTemporary = false;
        try
        {
            using var source = File.OpenRead(stagedFile);
            Directory.CreateDirectory(directory);
            using (var target = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                createdTemporary = true;
                source.CopyTo(target);
                target.Flush(flushToDisk: true);
            }

            File.Move(temporary, destination, overwrite: true);
            return 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 1;
        }
        finally
        {
            if (createdTemporary) DeleteTemporaryFile(temporary);
        }
    }

    internal static void DeleteTemporaryFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Cleanup is best effort. Preserve the outcome of the save.
        }
    }
}
