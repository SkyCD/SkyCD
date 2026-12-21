using SkyCD.Presentation.Localization;
using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Microsoft.Extensions.Logging;
using SkyCD.UI.Components.VirtualFileDragDrop;
using SkyCD.UI.Components.VirtualFileDragDrop.Exceptions;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Sources.Live;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private const double InternetFileDragThreshold = 6;
    private (PointerPressedEventArgs Press, Point Origin, string FileId)? pendingInternetFileDrag;
    private bool internetFileDragActive;
    private CancellationTokenSource? internetDragAvailabilityCheck;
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

        MainBrowserItemsView.AddHandler(PointerPressedEvent, OnInternetFilePointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnInternetFilePointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => CancelPendingInternetDrag(), RoutingStrategies.Tunnel);
        Deactivated += (_, _) => CancelPendingInternetDrag();
    }

    private void CancelPendingInternetDrag()
    {
        pendingInternetFileDrag = null;
        internetDragAvailabilityCheck?.Cancel();
    }

    private void OnInternetFilePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        pendingInternetFileDrag = null;
        if (internetFileDragActive || e.Pointer.Type != PointerType.Mouse ||
            e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            e.Source is not Visual source || FindAncestor<TextBox>(source) is not null ||
            FindAncestor<ListBoxItem>(source)?.DataContext is not CatalogDocument { Type: CatalogDocumentType.File } document)
        {
            return;
        }

        pendingInternetFileDrag = (e, e.GetPosition(this), document.Id);
    }

    private async void OnInternetFilePointerMoved(object? sender, PointerEventArgs e)
    {
        if (pendingInternetFileDrag is not { } drag || !ReferenceEquals(drag.Press.Pointer, e.Pointer))
        {
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            pendingInternetFileDrag = null;
            return;
        }

        var distance = e.GetPosition(this) - drag.Origin;
        if (Math.Abs(distance.X) < InternetFileDragThreshold && Math.Abs(distance.Y) < InternetFileDragThreshold)
        {
            return;
        }

        pendingInternetFileDrag = null;
        await RunUiActionAsync(async () =>
        {
            if (ResolveInternetDownload(drag.FileId) is not { } file)
            {
                return;
            }

            e.Handled = true;
            internetFileDragActive = true;
            try
            {
                using (var cancellation = new CancellationTokenSource())
                {
                    internetDragAvailabilityCheck = cancellation;
                    try
                    {
                        if (!await ServiceProvider.Resolve<CatalogServiceHost>().LiveSourceFileExistsAsync(file, cancellation.Token))
                        {
                            if (subscribedViewModel is { } viewModel)
                                viewModel.StatusText = LocalizationService.Current.Get(AppUiKeys.InternetFileNoLongerExists);
                            return;
                        }
                        cancellation.Token.ThrowIfCancellationRequested();
                    }
                    finally
                    {
                        internetDragAvailabilityCheck = null;
                    }
                }
                await internetFileDrag.StartAsync(this, drag.Press, new InternetSourceDragItem(drag.FileId, file));
            }
            catch (InvalidVirtualFileNameException ex)
            {
                throw new IOException(LocalizationService.Current.Get(AppUiKeys.InternetFileInvalidName), ex);
            }
            catch (VirtualFileDragUnavailableException ex)
            {
                throw new PlatformNotSupportedException(LocalizationService.Current.Get(AppUiKeys.InternetFileDragUnavailable), ex);
            }
            finally
            {
                internetFileDragActive = false;
            }
        });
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
