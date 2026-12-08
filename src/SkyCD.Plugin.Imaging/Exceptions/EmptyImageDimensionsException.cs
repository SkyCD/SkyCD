namespace SkyCD.Plugin.Imaging.Exceptions;

public sealed class EmptyImageDimensionsException : ImageRenderingException
{
    public EmptyImageDimensionsException(string subject, int width, int height)
        : base($"{subject} reports an empty image of {width}x{height}")
    {
    }
}
