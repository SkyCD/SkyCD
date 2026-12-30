using SkyCD.Presentation.Localization;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Microsoft.Extensions.Logging;
using SkyCD.UI.Components.VirtualFileDragDrop;
using SkyCD.UI.Components.VirtualFileDragDrop.Events;
using SkyCD.UI.Components.VirtualFileDragDrop.Exceptions;
using SkyCD.App.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Sources.Live;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private readonly VirtualFileDragDrop internetFileDrag = new();

    private sealed record InternetSourceDragItem(string Id, InternetSourceFile File) : IVirtualFileDragItem
    {
        public string FileName => File.Name;
    }

    private void InitializeInternetFileDrag()
    {
        internetFileDrag.CanDrop += (_, args) =>
            args.Cancel = args.Item is not InternetSourceDragItem item || !item.File.CanDrop;
        internetFileDrag.WriteRequested += request => request.Item is InternetSourceDragItem item
            ? DownloadDroppedFileAsync(item.File, request.Stream, request.CancellationToken)
            : null;

        var behavior = new VirtualFileDragBehavior<CatalogDocument>(this, MainBrowserItemsView, ResolveInternetDragItem);
        behavior.DragRequested += OnInternetFileDragRequested;
    }

    private static CatalogDocument? ResolveInternetDragItem(PointerPressedEventArgs press) =>
        FindAncestor<ListBoxItem>(press.Source as Visual)?.DataContext is CatalogDocument { Type: CatalogDocumentType.File } document
            ? document
            : null;

    private void OnInternetFileDragRequested(object? sender, VirtualFileDragRequestedEventArgs<CatalogDocument> request)
    {
        _ = RunUiActionAsync(async () =>
        {
            if (ResolveInternetDownload(request.Item.Id) is not { } file)
                return;

            try
            {
                await request.AcceptAsync(
                    cancellationToken => CheckInternetFileAvailabilityAsync(file, cancellationToken),
                    () => internetFileDrag.StartAsync(this, request.Press, new InternetSourceDragItem(request.Item.Id, file)));
            }
            catch (InvalidVirtualFileNameException ex)
            {
                throw new IOException(LocalizationService.Current.Get(AppUiKeys.InternetFileInvalidName), ex);
            }
            catch (VirtualFileDragUnavailableException ex)
            {
                throw new PlatformNotSupportedException(LocalizationService.Current.Get(AppUiKeys.InternetFileDragUnavailable), ex);
            }
        });
    }

    private async Task<bool> CheckInternetFileAvailabilityAsync(InternetSourceFile file, CancellationToken cancellationToken)
    {
        var exists = await ServiceProvider.Resolve<CatalogServiceHost>().LiveSourceFileExistsAsync(file, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!exists && subscribedViewModel is { } viewModel)
            viewModel.StatusText = LocalizationService.Current.Get(AppUiKeys.InternetFileNoLongerExists);

        return exists;
    }

    private InternetSourceFile? ResolveInternetDownload(string fileId)
    {
        var file = subscribedViewModel?.GetInternetSourceFile(fileId);
        return file?.LiveFolderType is { } type && !pluginManager.GetCapabilities<ILiveSourceCapability>().Any(source =>
            source is IInternetSourceCapability && source.SupportedFolderTypes.Contains(type, StringComparer.Ordinal))
            ? null
            : file;
    }

    private async Task DownloadDroppedFileAsync(InternetSourceFile file, Stream target, CancellationToken cancellationToken)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var transferId = Guid.NewGuid();
        var dialog = new InternetFileDownloadWindow(file.Name, cancellation);
        var dialogClosed = dialog.ShowDialog(this);
        try
        {
            logger.LogInformation("Downloading internet file {TransferId} from source {SourceId} (catalog size: {ExpectedBytes} bytes).",
                transferId, file.Source.Id, file.Size);
            await ServiceProvider.Resolve<CatalogServiceHost>().CopyLiveSourceFileAsync(file, target, cancellation.Token);

            logger.LogInformation("Downloaded internet file {TransferId} ({Bytes} bytes).", transferId, target.Position);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            logger.LogInformation("Internet file download {TransferId} was canceled.", transferId);
            throw;
        }
        catch (Exception exception)
        {
            logger.LogError("Internet file download {TransferId} failed ({ExceptionType}).",
                transferId, exception.GetType().FullName);
            throw;
        }
        finally
        {
            dialog.Close();
            await dialogClosed;
        }
    }
}
