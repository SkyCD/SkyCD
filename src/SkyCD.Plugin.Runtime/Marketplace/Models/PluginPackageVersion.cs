using System;
using NuGet.Versioning;
using SkyCD.Plugin.Runtime.Marketplace.Exceptions;

namespace SkyCD.Plugin.Runtime.Marketplace.Models;

/// <summary>A NuGet package version from a feed or publisher manifest.</summary>
public sealed class PluginPackageVersion : IComparable<PluginPackageVersion>, IEquatable<PluginPackageVersion>
{
    private readonly NuGetVersion version;

    private PluginPackageVersion(NuGetVersion version, string original)
    {
        this.version = version;
        Original = original;
        Normalized = version.ToNormalizedString();
    }

    /// <summary>The original version text with surrounding whitespace removed.</summary>
    public string Original { get; }

    /// <summary>NuGet normalized version without build metadata, used as the cache key.</summary>
    public string Normalized { get; }

    /// <summary>SemVer build metadata, or <see langword="null"/>. Ignored for ordering and identity.</summary>
    public string? Metadata => version.HasMetadata ? version.Metadata : null;

    public bool IsPrerelease => version.IsPrerelease;
    public int Major => version.Major;
    public int Minor => version.Minor;
    public int Patch => version.Patch;

    /// <summary>The major.minor.patch part, suitable for comparing against a host version.</summary>
    public Version ToVersion()
    {
        return new Version(Major, Minor, Patch);
    }

    public static bool TryParse(string? text, out PluginPackageVersion? version)
    {
        version = null;
        var original = text?.Trim();
        if (original is null || !NuGetVersion.TryParse(original, out var parsed))
        {
            return false;
        }

        version = new PluginPackageVersion(parsed, original);
        return true;
    }

    /// <summary>Parses a version or throws <see cref="InvalidPluginPackageVersionException"/>.</summary>
    public static PluginPackageVersion Parse(string? text)
    {
        if (!TryParse(text, out var version))
        {
            throw new InvalidPluginPackageVersionException(text ?? string.Empty);
        }

        return version!;
    }

    public int CompareTo(PluginPackageVersion? other)
    {
        return VersionComparer.VersionRelease.Compare(version, other?.version);
    }

    public bool Equals(PluginPackageVersion? other)
    {
        return VersionComparer.VersionRelease.Equals(version, other?.version);
    }

    public override bool Equals(object? obj)
    {
        return obj is PluginPackageVersion other && Equals(other);
    }

    public override int GetHashCode()
    {
        return VersionComparer.VersionRelease.GetHashCode(version);
    }

    public override string ToString()
    {
        return Original;
    }

    public static bool operator <(PluginPackageVersion? left, PluginPackageVersion? right)
    {
        return left is null ? right is not null : left.CompareTo(right) < 0;
    }

    public static bool operator >(PluginPackageVersion? left, PluginPackageVersion? right)
    {
        return left is not null && left.CompareTo(right) > 0;
    }

    public static bool operator <=(PluginPackageVersion? left, PluginPackageVersion? right)
    {
        return left is null || left.CompareTo(right) <= 0;
    }

    public static bool operator >=(PluginPackageVersion? left, PluginPackageVersion? right)
    {
        return left is null ? right is null : left.CompareTo(right) >= 0;
    }

    public static bool operator ==(PluginPackageVersion? left, PluginPackageVersion? right)
    {
        return left is null ? right is null : left.Equals(right);
    }

    public static bool operator !=(PluginPackageVersion? left, PluginPackageVersion? right)
    {
        return !(left == right);
    }
}
