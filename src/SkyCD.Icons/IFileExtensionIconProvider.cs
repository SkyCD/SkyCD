using Avalonia.Media.Imaging;

namespace SkyCD.Icons;

internal interface IFileExtensionIconProvider
{
    Bitmap? ResolveExtensionIcon(string extension, int pixelSize = 16);
}
