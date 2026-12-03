using System.IO.Compression;
using System.Reflection;
using System.Runtime.Loader;
using SkyCD.Plugin.Release;
using SkyCD.SDK.Capabilities.Media;

namespace SkyCD.Image.PackageProbe;

public static class ImagePackageProbe
{
    public const string PluginId = "SkyCD.Plugin.Metadata.Image";

    public static async Task RunAsync(string package)
    {
        var filename = Path.GetFileName(package);
        var version = filename.StartsWith(PluginId + ".", StringComparison.Ordinal) && filename.EndsWith(".nupkg", StringComparison.Ordinal)
            ? filename[(PluginId.Length + 1)..^6] : "";
        if (!ReleaseOptions.IsVersion(version))
            throw new InvalidDataException("The selected Image package filename must contain a supported version.");
        PackageInspector.Inspect(package, PluginId, version);
        var configured = Environment.GetEnvironmentVariable("SKYCD_IMAGE_PROBE_DIRECTORY");
        if (configured is not null && Directory.Exists(configured))
            throw new InvalidDataException("The Image probe extraction directory must not already exist.");
        var root = configured is null ? Directory.CreateTempSubdirectory("image-installed-probe-") : Directory.CreateDirectory(configured);
        try
        {
            ZipFile.ExtractToDirectory(package, root.FullName);
            var entry = FindEntry(root.FullName);
            var context = new InstalledContext(entry);
            var assembly = context.LoadFromAssemblyPath(entry);
            var metadata = (IMediaMetadataCapability)Activator.CreateInstance(assembly.GetType(PluginId + ".VectorImagePlugin", true)!)!;
            var preview = (IMediaPreviewCapability)Activator.CreateInstance(assembly.GetType(PluginId + ".VectorImagePreviewPlugin", true)!)!;
            var svg = """
                <svg xmlns="http://www.w3.org/2000/svg" width="320" height="180" viewBox="0 0 320 180"><rect width="320" height="180" fill="blue"/></svg>
                """u8.ToArray();
            using var compressed = new MemoryStream();
            using (var gzip = new GZipStream(compressed, CompressionLevel.SmallestSize, true))
                gzip.Write(svg);
            var plain = await Read(".svg", svg);
            var zipped = await Read(".svgz", compressed.ToArray());
            if (!plain.AsSpan().SequenceEqual(zipped))
                throw new InvalidDataException("Installed SVGZ preview differs from the equivalent SVG preview.");

            async Task<byte[]> Read(string extension, byte[] input)
            {
                var item = new MediaItem(extension, "image/svg+xml", input.Length);
                var values = (await metadata.ExtractAsync(item, new MemorySource(input), null, CancellationToken.None)).Values;
                if (values.Single(value => value.Key == "Format").Text != extension[1..]
                    || values.Single(value => value.Key == "Width").Integer != 320
                    || values.Single(value => value.Key == "Height").Integer != 180)
                    throw new InvalidDataException("Installed vector metadata does not match the probe fixture.");
                var artifacts = (await preview.GeneratePreviewAsync(item, new MemorySource(input), null, CancellationToken.None)).Artifacts;
                if (artifacts.Count != 1)
                    throw new InvalidDataException($"Installed {extension} preview returned {artifacts.Count} artifacts. {context.DependencyFailure}");
                var artifact = artifacts[0];
                if (artifact.ContentType != "image/jpeg" || JpegDimensions(artifact.Data.Span) != (320, 180))
                    throw new InvalidDataException("Installed vector preview is not the expected JPEG.");
                return artifact.Data.ToArray();
            }
        }
        finally
        {
            // Windows retains loaded DLLs until this short-lived probe process exits.
            if (!OperatingSystem.IsWindows())
                root.Delete(true);
        }
    }

    public static string FindEntry(string root)
    {
        var entries = Directory.GetFiles(root, PluginId + ".dll", SearchOption.AllDirectories);
        if (entries.Length != 1 || !File.Exists(Path.ChangeExtension(entries[0], ".deps.json")))
            throw new InvalidDataException("The selected Image package must have one entry DLL with a dependency manifest.");
        return entries[0];
    }

    public static (int Width, int Height) JpegDimensions(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 4 || bytes[0] != 0xff || bytes[1] != 0xd8)
            throw new InvalidDataException("The preview is not a JPEG.");
        var offset = 2;
        while (offset + 4 <= bytes.Length)
        {
            if (bytes[offset++] != 0xff)
                break;
            while (offset < bytes.Length && bytes[offset] == 0xff)
                offset++;
            if (offset >= bytes.Length)
                break;
            var marker = bytes[offset++];
            if (marker is 0xd9 or 0xda)
                break;
            if (offset + 2 > bytes.Length)
                break;
            var length = (bytes[offset] << 8) | bytes[offset + 1];
            if (length < 2 || length > bytes.Length - offset)
                break;
            if (marker is 0xc0 or 0xc1 or 0xc2)
            {
                if (length < 8)
                    break;
                return ((bytes[offset + 5] << 8) | bytes[offset + 6], (bytes[offset + 3] << 8) | bytes[offset + 4]);
            }
            offset += length;
        }
        throw new InvalidDataException("The preview JPEG has no valid frame dimensions.");
    }

    public sealed class InstalledContext(string entry) : AssemblyLoadContext
    {
        private readonly AssemblyDependencyResolver resolver = new(entry);
        private readonly string root = Path.GetDirectoryName(Path.GetFullPath(entry))!;
        public string? DependencyFailure { get; private set; }

        public string RequireInstalledPath(string? path)
        {
            if (path is null || !Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar).All(part => part != "..")
                || Path.IsPathRooted(Path.GetRelativePath(root, path)))
                throw new DllNotFoundException("Image dependencies must resolve inside the selected extracted package.");
            return path;
        }

        protected override Assembly? Load(AssemblyName name)
        {
            if (name.Name == typeof(IMediaMetadataCapability).Assembly.GetName().Name)
                return null;
            var path = resolver.ResolveAssemblyToPath(name);
            if (path is not null)
                return LoadFromAssemblyPath(RequireInstalledPath(path));
            if (name.Name is "System" or "netstandard" || name.Name?.StartsWith("System.", StringComparison.Ordinal) == true)
                return null;
            DependencyFailure = $"Managed dependency {name.Name} is missing from the selected package.";
            throw new FileNotFoundException(DependencyFailure, name.Name);
        }

        public static bool IsWindowsSystemLibrary(string name) =>
            name.Equals("kernel32", StringComparison.OrdinalIgnoreCase) || name.Equals("kernel32.dll", StringComparison.OrdinalIgnoreCase);

        public string ResolveNativePath(string name)
        {
            // SkiaSharp uses Kernel32 to load its own packaged native DLL on Windows.
            // Load this single OS dependency by absolute system path, never from a plugin or search path.
            if (OperatingSystem.IsWindows() && IsWindowsSystemLibrary(name))
                return Path.Combine(Environment.SystemDirectory, "kernel32.dll");
            var path = resolver.ResolveUnmanagedDllToPath(name);
            if (path is null)
            {
                DependencyFailure = $"Native dependency {name} is missing at its manifest-declared path in the selected package.";
                throw new DllNotFoundException(DependencyFailure);
            }
            return RequireInstalledPath(path);
        }

        protected override IntPtr LoadUnmanagedDll(string name) => LoadUnmanagedDllFromPath(ResolveNativePath(name));
    }

    private sealed class MemorySource(byte[] bytes) : IMediaSource
    {
        public long Length => bytes.Length;
        public ValueTask<ReadOnlyMemory<byte>> ReadAsync(long offset, int count, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<ReadOnlyMemory<byte>>(bytes.AsMemory(checked((int)offset), count));
        }
    }
}
