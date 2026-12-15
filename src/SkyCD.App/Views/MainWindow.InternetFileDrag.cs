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
using SkyCD.App.InternetSources;
using SkyCD.Core.DependencyInjection;
using SkyCD.Documents;
using SkyCD.Documents.Enum;
using SkyCD.Presentation.Catalog;
using SkyCD.Presentation.Scanning;
using SkyCD.SDK.Capabilities.Sources;
using SkyCD.SDK.Capabilities.Sources.RemoteCatalog;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private const double InternetFileDragThreshold = 6;
    private (PointerPressedEventArgs Press, Point Origin, string FileId)? pendingInternetFileDrag;
    private CancellationTokenSource? internetDragLookup;
    private bool internetFileDragActive;

    private void InitializeInternetFileDrag()
    {
        MainBrowserItemsView.AddHandler(PointerPressedEvent, OnInternetFilePointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnInternetFilePointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => CancelPendingInternetDrag(), RoutingStrategies.Tunnel);
        Deactivated += (_, _) => CancelPendingInternetDrag();
    }

    private void CancelPendingInternetDrag()
    {
        pendingInternetFileDrag = null;
        internetDragLookup?.Cancel();
    }

    private void OnInternetFilePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        CancelPendingInternetDrag();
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
        using var lookup = new CancellationTokenSource();
        internetDragLookup = lookup;
        await RunUiActionAsync(async () =>
        {
            InternetSourceFile? file;
            try
            {
                file = await ResolveInternetDownloadAsync(drag.FileId, lookup.Token);
                lookup.Token.ThrowIfCancellationRequested();
            }
            finally
            {
                if (ReferenceEquals(internetDragLookup, lookup))
                {
                    internetDragLookup = null;
                }
            }

            if (file is null)
            {
                return;
            }

            e.Handled = true;
            internetFileDragActive = true;
            try
            {
                var canDrop = file.CanDrop;
                if (OperatingSystem.IsLinux() && TryGetPlatformHandle()?.HandleDescriptor == "XID")
                {
                    if (canDrop && !LinuxDirectSaveDrag.IsValidName(file.Name))
                    {
                        throw new IOException(LocalizationService.Current.Get(AppUiKeys.InternetFileInvalidName));
                    }

                    e.Pointer.Capture(null);
                    await new LinuxDirectSaveDrag(file.Name, canDrop ? path => SaveDroppedFileAsync(file, path) : null)
                        .RunAsync(PlatformImpl);
                }
                else if (!canDrop)
                {
                    await DragDrop.DoDragDropAsync(drag.Press, new DataTransfer(), DragDropEffects.None);
                }
                else if (OperatingSystem.IsWindows())
                {
                    if (!WindowsVirtualFileDrag.IsValidName(file.Name))
                    {
                        throw new IOException(LocalizationService.Current.Get(AppUiKeys.InternetFileInvalidName));
                    }

                    e.Pointer.Capture(null);
                    using var windowsDrag = new WindowsVirtualFileDrag(
                        file.Name, path => DownloadDroppedFileAsync(file, path));
                    windowsDrag.Run();
                }
                else if (OperatingSystem.IsMacOS() &&
                         TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } window)
                {
                    if (!MacFilePromiseDrag.IsValidName(file.Name))
                    {
                        throw new IOException(LocalizationService.Current.Get(AppUiKeys.InternetFileInvalidName));
                    }

                    e.Pointer.Capture(null);
                    await new MacFilePromiseDrag(file.Name, path => SaveDroppedFileAsync(file, path),
                        error => _ = RunUiActionAsync(() => Task.FromException(error))).RunAsync(window.Handle);
                }
                else
                {
                    // Start a native feedback-only drag on desktops with no file-promise protocol.
                    await DragDrop.DoDragDropAsync(drag.Press, new DataTransfer(), DragDropEffects.None);
                    throw new PlatformNotSupportedException(LocalizationService.Current.Get(AppUiKeys.InternetFileDragUnavailable));
                }
            }
            finally
            {
                internetFileDragActive = false;
            }
        });
    }

    private async Task<InternetSourceFile?> ResolveInternetDownloadAsync(string fileId, CancellationToken cancellationToken)
    {
        if (subscribedViewModel is not { } viewModel)
        {
            return null;
        }

        var file = await viewModel.GetInternetSourceFileAsync(fileId, cancellationToken);
        if (!ReferenceEquals(subscribedViewModel, viewModel))
        {
            return null;
        }

        return file?.LiveFolderType is { } type && !pluginManager.GetCapabilities<ILiveSource>().Any(source =>
            source.Type == LiveSourceType.InternetSource && source is IRemoteCatalogFileSession && source.SupportedFolderTypes.Contains(type, StringComparer.Ordinal))
            ? null
            : file;
    }

    private async Task SaveDroppedFileAsync(InternetSourceFile file, string destination)
    {
        var path = Path.Combine(Path.GetDirectoryName(destination)!, $".skycd-drop-{Guid.NewGuid():N}");
        try
        {
            await DownloadDroppedFileAsync(file, path);
            File.Move(path, destination, overwrite: false);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private async Task DownloadDroppedFileAsync(InternetSourceFile file, string path)
    {
        using var cancellation = new CancellationTokenSource();
        var transferId = Guid.NewGuid();
        var dialog = new InternetFileDownloadWindow(file.Name, cancellation);
        var dialogClosed = dialog.ShowDialog(this);
        try
        {
            logger.LogInformation("Downloading internet file {TransferId} from source {SourceId} (catalog size: {ExpectedBytes} bytes).",
                transferId, file.Source.Id, file.Size);
            long bytes;
            await using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                             bufferSize: 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                if (file.LiveDocumentId is not null)
                {
                    await ServiceProvider.Resolve<CatalogServiceHost>().CopyLiveSourceFileAsync(file, target, cancellation.Token);
                }
                else
                {
                    await file.CopyLegacyFileAsync!(target, cancellation.Token);
                }
                bytes = target.Position;
            }

            logger.LogInformation("Downloaded internet file {TransferId} ({Bytes} bytes).", transferId, bytes);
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
