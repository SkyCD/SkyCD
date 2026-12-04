using System;
using System.IO;

namespace SkyCD.Plugin.Metadata.OpenSubtitles.Configuration;

internal sealed class OpenSubtitlesSettings
{
    private readonly string path;

    internal OpenSubtitlesSettings() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SkyCD", "opensubtitles.key"))
    {
    }

    internal OpenSubtitlesSettings(string path) => this.path = path;

    internal string? ReadKey()
    {
        try
        {
            return File.ReadAllText(path).Trim();
        }
        catch (FileNotFoundException)
        {
            return null;
        }
        catch (DirectoryNotFoundException)
        {
            return null;
        }
    }

    internal void WriteKey(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            File.Delete(path);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N");
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            using (var writer = new StreamWriter(new FileStream(temp, options))) writer.Write(key);
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
