using System.IO;

namespace SkyCD.Presentation.Exceptions;

public sealed class MediaDriveNotReadyException : IOException
{
    public MediaDriveNotReadyException(string driveName)
        : base($"The media drive '{driveName}' is not ready or has been ejected.")
    {
        DriveName = driveName;
    }

    public string DriveName { get; }
}
