using System;

namespace SkyCD.Plugin.Imaging.Exceptions;

/// <summary>A failure while decoding, drawing, or encoding an image.</summary>
public abstract class ImageRenderingException : Exception
{
    private protected ImageRenderingException(string message)
        : base(message)
    {
    }
}
