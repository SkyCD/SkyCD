namespace SkyCD.Plugin.Imaging.Exceptions;

public sealed class UnrecognizedImageContainerException : ImageRenderingException
{
    public UnrecognizedImageContainerException(string subject)
        : base($"{subject} is not a recognized image container")
    {
    }
}
