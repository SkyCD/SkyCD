using System.IO;

namespace SkyCD.Presentation.Exceptions;

public sealed class MediaDriveInaccessibleException : IOException
{
    public MediaDriveInaccessibleException(string driveName, string reason)
        : base($"The media drive '{driveName}' is inaccessible: {reason}.")
    {
        DriveName = driveName;
    }

    public string DriveName { get; }
}
