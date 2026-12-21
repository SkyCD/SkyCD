using SkyCD.Media.Imaging.Icons;

namespace SkyCD.Icons;

internal sealed class PortableExtensionIconProvider
{
    public static PortableExtensionIconProvider Instance { get; } = new();

    public byte[]? ResolveExtensionIcon(string extension, int pixelSize = 16) =>
        FileIconResolver.NormalizeExtension(extension) switch
        {
            "installer" => FileTypeIconRenderer.RenderInstallationPackage(pixelSize),
            "scd" or "ascd" or "cscd" => FileTypeIconRenderer.RenderFileType("iso", pixelSize),
            var normalized => FileTypeIconRenderer.RenderFileType(normalized, pixelSize)
        };
}
