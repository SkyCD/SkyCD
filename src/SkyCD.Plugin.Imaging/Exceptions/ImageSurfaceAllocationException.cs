namespace SkyCD.Plugin.Imaging.Exceptions;

public sealed class ImageSurfaceAllocationException : ImageRenderingException
{
    public ImageSurfaceAllocationException(int width, int height)
        : base($"a {width}x{height} surface could not be allocated")
    {
    }
}
