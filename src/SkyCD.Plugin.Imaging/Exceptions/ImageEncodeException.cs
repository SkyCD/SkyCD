namespace SkyCD.Plugin.Imaging.Exceptions;

public sealed class ImageEncodeException : ImageRenderingException
{
    public ImageEncodeException(string subject)
        : base($"{subject} could not be encoded")
    {
    }
}
