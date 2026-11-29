using System;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Exceptions;

/// <summary>Exception thrown when a YAML or TOML source exceeds the plugin's own byte limit.</summary>
public sealed class ConfigFilesSourceTooLargeException : Exception
{
    public ConfigFilesSourceTooLargeException(long length, long maximum)
        : base($"The document is {length} bytes, above the limit of {maximum} bytes.")
    {
        Length = length;
        Maximum = maximum;
    }

    /// <summary>The source length that was rejected.</summary>
    public long Length { get; }

    /// <summary>The configured maximum.</summary>
    public long Maximum { get; }
}
