
using System.Linq;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.SDK.FileFormats;
using SkyCD.SDK.FileFormats.Reading;

using SkyCD.SDK.Database.Catalog;

namespace Tests.PluginSlice;

// The test project copies this assembly into lib/<tfm>/ of fixture packages. It is never loaded by the installer.

/// <summary>Plugin container marker used only as package content.</summary>
public sealed class SlicePlugin;

/// <summary>File format capability used only as package content.</summary>
public sealed class SliceFormatCapability : IFileReaderCapability
{
    public FileFormatDescriptor SupportedFormat { get; } = new("slip.slice", "Slip slice", [".slip"],
        ["application/x-slip"], true, false);

    public Task ReadAsync(string sourcePath, ICatalog catalog, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}

/// <summary>Marker that would run code if the installer loaded assemblies.</summary>
[Obsolete("Not executed by the installer.", error: false)]
public static class SliceMarkers
{
    public static IReadOnlyCollection<string> All => ["slice"];
}
