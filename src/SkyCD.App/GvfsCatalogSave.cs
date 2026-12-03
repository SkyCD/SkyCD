using System;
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
            if (!Mount(root))
            {
                return false;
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
                                          or TypeInitializationException)
        {
            return null;
        }
    }

    private static bool Mount(Gio.File root)
    {
        using var context = GLib.MainContext.New();
        context.PushThreadDefault();
        try
        {
            // The admin mount is private to this GIO client. GirCore 0.8.1 exposes
            // the start of this async operation only through its native bindings.
            bool? mounted = null;
            Gio.Internal.AsyncReadyCallback callback = (source, result, _) =>
            {
                var succeeded = Gio.Internal.File.MountEnclosingVolumeFinish(source, result, out var error);
                using (error)
                {
                    mounted = succeeded || (error is { IsInvalid: false }
                        && new GLib.Quark(error.GetDomain()).Equals(Gio.Functions.IoErrorQuark())
                        && error.GetCode() == (int)Gio.IOErrorEnum.AlreadyMounted);
                }
            };
            Gio.Internal.File.MountEnclosingVolume(root.Handle.DangerousGetHandle(), Gio.MountMountFlags.None,
                IntPtr.Zero, IntPtr.Zero, callback, IntPtr.Zero);
            while (!mounted.HasValue)
            {
                context.Iteration(mayBlock: true);
            }

            GC.KeepAlive(callback);
            return mounted.Value;
        }
        finally
        {
            context.PopThreadDefault();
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
