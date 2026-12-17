using System.IO;

namespace SkyCD.Presentation.Exceptions;

public sealed class MediaDriveNotFoundException : DriveNotFoundException
{
    public MediaDriveNotFoundException(string driveName)
        : base($"The specified media drive was not found: '{driveName}'.")
    {
        DriveName = driveName;
    }

    public string DriveName { get; }
}
