using System.IO;

namespace SkyCD.Presentation.Exceptions;

public sealed class DirectoryToScanNotFoundException : DirectoryNotFoundException
{
    public DirectoryToScanNotFoundException(string path)
        : base($"The specified folder to scan does not exist: '{path}'.")
    {
        Path = path;
    }

    public string Path { get; }
}
