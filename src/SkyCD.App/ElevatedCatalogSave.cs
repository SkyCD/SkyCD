using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace SkyCD.App;

internal static class ElevatedCatalogSave
{
    internal const string Command = "--commit-elevated-catalog-save";

    private const string MacAuthorizationScript = """
        on run commandArguments
            set commandLine to ""
            repeat with argument in commandArguments
                set commandLine to commandLine & " " & quoted form of (contents of argument)
            end repeat
            do shell script commandLine with administrator privileges
        end run
        """;

    internal static bool IsSupported =>
        OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsLinux();

    internal static FileStream OpenStagingFile(string directory)
    {
        var path = Path.Combine(directory, $"skycd-{Guid.NewGuid():N}.tmp");
        try
        {
            return new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new CatalogSaveStagingException(directory, exception);
        }
    }

    internal static async Task<bool> CommitAsync(string stagedFile, string destination)
    {
        if (OperatingSystem.IsLinux() &&
            await Task.Run(() => GvfsCatalogSave.TryCommit(stagedFile, destination)) is { } gvfsResult)
        {
            return gvfsResult;
        }

        return await RunElevatedAsync(Command, stagedFile, destination) == 0;
    }

    internal static async Task<int?> RunElevatedAsync(string command, params string[] arguments)
    {
        if (Environment.ProcessPath is not { } executable) return null;

        var startInfo = new ProcessStartInfo
        {
            WorkingDirectory = AppContext.BaseDirectory
        };
        if (OperatingSystem.IsWindows())
        {
            startInfo.FileName = executable;
            startInfo.UseShellExecute = true;
            startInfo.Verb = "runas";
        }
        else if (OperatingSystem.IsMacOS())
        {
            startInfo.FileName = "/usr/bin/osascript";
            startInfo.ArgumentList.Add("-e");
            startInfo.ArgumentList.Add(MacAuthorizationScript);
            startInfo.ArgumentList.Add("--");
            startInfo.ArgumentList.Add(executable);
        }
        else
        {
            startInfo.FileName = "/usr/bin/pkexec";
            startInfo.ArgumentList.Add("--disable-internal-agent");
            startInfo.ArgumentList.Add(executable);
        }

        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
        {
            startInfo.ArgumentList.Add(typeof(ElevatedCatalogSave).Assembly.Location);
        }

        startInfo.ArgumentList.Add(command);
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        try
        {
            using var process = Process.Start(startInfo);
            if (process is null) return null;
            await process.WaitForExitAsync();
            return process.ExitCode;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    internal static int Commit(string stagedFile, string destination)
    {
        if (!Path.IsPathFullyQualified(stagedFile) || !Path.IsPathFullyQualified(destination)
            || Path.GetDirectoryName(destination) is not { } directory)
        {
            return 1;
        }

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
