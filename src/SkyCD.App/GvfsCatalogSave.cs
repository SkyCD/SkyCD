using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace SkyCD.App;

internal static class GvfsCatalogSave
{
    internal static bool? TryCommit(string stagedFile, string destination)
    {
        try
        {
            Gio.Module.Initialize();
            using var vfs = Gio.Vfs.GetDefault();
            if (!vfs.GetSupportedUriSchemes().Contains("admin", StringComparer.Ordinal))
            {
                return null;
            }

            const string rootUri = "admin:///";
            var root = Gio.FileHelper.NewForUri(rootUri);
            using var rootLifetime = root as IDisposable;
            if (!IsMounted(root))
            {
                if (!File.Exists("/usr/bin/gio"))
                {
                    return null;
                }

                // GVfs requires an explicit mount for admin URLs. Its desktop daemon
                // handles authentication independently of the SkyCD process.
                var startInfo = new ProcessStartInfo("/usr/bin/gio");
                startInfo.ArgumentList.Add("mount");
                startInfo.ArgumentList.Add(rootUri);
                using var process = Process.Start(startInfo);
                if (process is null)
                {
                    return false;
                }

                process.WaitForExit();
                if (process.ExitCode != 0 && !IsMounted(root))
                {
                    return false;
                }
            }

            return Commit(stagedFile, GetAdminUri(destination));
        }
        catch (GLib.GException exception)
        {
            exception.Dispose();
            // A failed attempt can include declined authentication. Avoid a second prompt.
            return false;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException
                                          or TypeInitializationException or Win32Exception)
        {
            return null;
        }
    }

    private static bool IsMounted(Gio.File root)
    {
        try
        {
            using var mount = root.FindEnclosingMount(null) as IDisposable;
            return mount is not null;
        }
        catch (GLib.GException exception)
        {
            exception.Dispose();
            return false;
        }
    }

    internal static string GetAdminUri(string path) =>
        "admin://" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString));

    internal static bool Commit(string stagedFile, string destinationUri)
    {
        var source = Gio.FileHelper.NewForPath(stagedFile);
        using var sourceLifetime = source as IDisposable;
        var destination = Gio.FileHelper.NewForUri(destinationUri);
        using var destinationLifetime = destination as IDisposable;
        var parent = destination.GetParent();
        using var parentLifetime = parent as IDisposable;
        if (parent is null)
        {
            return false;
        }

        var temporary = parent.GetChild($".skycd-{Guid.NewGuid():N}.tmp");
        using var temporaryLifetime = temporary as IDisposable;
        var createdTemporary = false;
        try
        {
            using var input = source.Read(null);
            using (var output = temporary.Create(Gio.FileCreateFlags.None, null))
            {
                createdTemporary = true;
                if (output.Splice(input, Gio.OutputStreamSpliceFlags.None, null) < 0 || !output.Close(null))
                {
                    return false;
                }
            }

            var committed = temporary.Move(destination,
                Gio.FileCopyFlags.Overwrite | Gio.FileCopyFlags.NoFallbackForMove, null, static (_, _, _) => { });
            createdTemporary = !committed;
            return committed;
        }
        finally
        {
            if (createdTemporary)
            {
                try
                {
                    temporary.Delete(null);
                }
                catch (GLib.GException exception)
                {
                    exception.Dispose();
                    // Preserve the original write failure if cleanup fails.
                }
            }
        }
    }
}
