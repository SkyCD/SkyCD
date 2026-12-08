namespace SkyCD.Plugin.Imaging.Exceptions;

public sealed class ImageDecodeException : ImageRenderingException
{
    public ImageDecodeException(string subject)
        : base($"{subject} pixels could not be decoded")
    {
    }
}
