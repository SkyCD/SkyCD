namespace SkyCD.Plugin.Imaging.Exceptions;

public sealed class ImagePixelLimitExceededException : ImageRenderingException
{
    public ImagePixelLimitExceededException(string subject, int width, int height)
        : base($"{subject} decodes to {width}x{height}, above the pixel bound")
    {
    }
}
