using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SkyCD.Presentation.ViewModels;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Services;
using SkyCD.UI.Capture;

namespace SkyCD.Presentation.Sources;

/// <summary>
/// Routes a source-factory plugin's frames into the live main window. The view model is resolved on each
/// call because the host window can be rebuilt while a source keeps running.
/// </summary>
public sealed class SourceFactoryHostApi(Func<MainWindowViewModel> resolveViewModel) :
    ISourceFactoryHostApi, ICaptureFolderPauseState, ICaptureRetentionHost, ISourceFactoryFolderHost, ISourceRecordImporter
{
    public string? CatalogPath => resolveViewModel().WritableSourceCatalogPath;

    public Task ImportAsync(SourceRecordImport request, CancellationToken cancellationToken = default) =>
        resolveViewModel().ImportSourceRecordsAsync(request, cancellationToken);

    public Task<IReadOnlyList<SourceFolderState>> ReadFoldersAsync(string catalogPath,
        CancellationToken cancellationToken = default) =>
        resolveViewModel().ReadSourceFoldersAsync(catalogPath, cancellationToken);

    public Task SaveFolderAsync(string catalogPath, SourceFolderState folder,
        CancellationToken cancellationToken = default) =>
        resolveViewModel().SaveSourceFolderAsync(catalogPath, folder, cancellationToken);

    /// <inheritdoc />
    public bool IsCatalogOpen => resolveViewModel().IsCaptureCatalogOpen;

    public bool IsCapturePaused(string sourceId, string folder, string? parentId) =>
        resolveViewModel().IsCapturePaused(sourceId, folder, parentId);

    public Task SetSourceFolderConfigurationAsync(SourceConfiguration source, string? parentId,
        IReadOnlyDictionary<string, string> configuration) =>
        resolveViewModel().EnsureCaptureFolderAsync(source.CatalogFolder, parentId, source.SourceId, configuration);

    public Task RemoveExpiredCaptureAsync(string sourceId, string folder, string? parentId, string path,
        CancellationToken cancellationToken) =>
        resolveViewModel().RemoveExpiredCaptureAsync(sourceId, folder, parentId, path, cancellationToken);

    /// <inheritdoc />
    public Task ImportSourceFilesAsync(IReadOnlyList<SourceFile> files,
        CancellationToken cancellationToken = default) =>
        resolveViewModel().ImportSourceFilesAsync(files, cancellationToken);

    /// <inheritdoc />
    public Task NotifyAsync(string message, CancellationToken cancellationToken = default) =>
        resolveViewModel().ReportCaptureMessageAsync(message, cancellationToken);
}
