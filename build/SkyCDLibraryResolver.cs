using System;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Loader;

namespace SkyCD.BuildOutput;

/// <summary>
/// Loads dependency assemblies and native libraries from the output <c>libraries</c> folder.
/// Compiled into executable projects by Directory.Build.targets.
/// </summary>
internal static class LibraryPathResolver
{
    [ModuleInitializer]
    internal static void Initialize()
    {
        string directoryName = "libraries";
        foreach (AssemblyMetadataAttribute metadata in typeof(LibraryPathResolver).Assembly
                     .GetCustomAttributes<AssemblyMetadataAttribute>())
        {
            if (string.Equals(metadata.Key, "SkyCDLibraryDirectory", StringComparison.Ordinal)
                && !string.IsNullOrWhiteSpace(metadata.Value))
            {
                directoryName = metadata.Value;
                break;
            }
        }

        string directory = Path.Combine(AppContext.BaseDirectory, directoryName);
        AssemblyLoadContext.Default.Resolving += (_, name) => ResolveManaged(directory, name);
        AssemblyLoadContext.Default.ResolvingUnmanagedDll += (_, name) => ResolveNative(directory, name);
    }

    private static Assembly? ResolveManaged(string directory, AssemblyName name)
    {
        if (string.IsNullOrEmpty(name.Name))
        {
            return null;
        }

        string path = Path.Combine(directory, name.Name + ".dll");
        return File.Exists(path) ? AssemblyLoadContext.Default.LoadFromAssemblyPath(path) : null;
    }

    private static IntPtr ResolveNative(string directory, string name)
    {
        string fileName = Path.HasExtension(name) ? Path.GetFileName(name) : name;
        string[] candidates = Path.HasExtension(name)
            ? [fileName]
            : [name + ".dll", "lib" + name + ".so", name + ".so", "lib" + name + ".dylib", name + ".dylib"];

        foreach (string candidate in candidates)
        {
            string path = Path.Combine(directory, candidate);
            if (File.Exists(path))
            {
                return NativeLibrary.Load(path);
            }
        }

        return IntPtr.Zero;
    }
}
