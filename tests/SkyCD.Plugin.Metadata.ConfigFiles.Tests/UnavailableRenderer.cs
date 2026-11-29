using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Plugin.Metadata.ConfigFiles.Export;
using SkyCD.Plugin.Metadata.ConfigFiles.Models;

namespace SkyCD.Plugin.Metadata.ConfigFiles.Tests;

internal sealed class UnavailableRenderer : IConfigFilesThumbnailRenderer
{
    public bool IsAvailable => false;

    public Task<byte[]?> RenderAsync(
        IReadOnlyList<ConfigFilesPreviewLine> lines,
        int maxDimension,
        CancellationToken cancellationToken) =>
        Task.FromResult<byte[]?>(null);
}
