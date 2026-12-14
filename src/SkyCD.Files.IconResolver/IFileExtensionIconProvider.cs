
namespace SkyCD.Files.IconResolver;

internal interface IFileExtensionIconProvider
{
    byte[]? ResolveExtensionIcon(string extension, int pixelSize = 16);
}
