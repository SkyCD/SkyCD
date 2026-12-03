using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Microsoft.Extensions.Logging;
using SkyCD.App.InternetSources;
using SkyCD.Documents;
using SkyCD.Presentation.Scanning;
using SkyCD.UI.Localization;

namespace SkyCD.App.Views;

public partial class MainWindow
{
    private const double InternetFileDragThreshold = 6;
    private (PointerPressedEventArgs Press, Point Origin, InternetSourceFile File)? pendingInternetFileDrag;
    private bool internetFileDragActive;

    private void InitializeInternetFileDrag()
    {
        MainBrowserItemsView.AddHandler(PointerPressedEvent, OnInternetFilePointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnInternetFilePointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, (_, _) => pendingInternetFileDrag = null, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => pendingInternetFileDrag = null;
    }

    private void OnInternetFilePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        pendingInternetFileDrag = null;
        if (internetFileDragActive || e.Pointer.Type != PointerType.Mouse ||
            e.GetCurrentPoint(this).Properties.PointerUpdateKind != PointerUpdateKind.LeftButtonPressed ||
            e.Source is not Visual source || FindAncestor<TextBox>(source) is not null ||
            FindAncestor<ListBoxItem>(source)?.DataContext is not CatalogDocument document ||
            subscribedViewModel?.GetInternetSourceFile(document.Id) is not { } file)
        {
            return;
        }

        pendingInternetFileDrag = (e, e.GetPosition(this), file);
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
        e.Handled = true;
        await RunUiActionAsync(async () =>
        {
            internetFileDragActive = true;
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    if (!WindowsVirtualFileDrag.IsValidName(drag.File.Name))
                    {
                        throw new IOException(LocalizationService.Current.Get(UiKeys.InternetFileInvalidName));
                    }

                    e.Pointer.Capture(null);
                    using var windowsDrag = new WindowsVirtualFileDrag(
                        drag.File.Name, path => DownloadDroppedFileAsync(drag.File, path));
                    windowsDrag.Run();
                }
                else if (OperatingSystem.IsLinux() && TryGetPlatformHandle()?.HandleDescriptor == "XID")
                {
                    if (!LinuxDirectSaveDrag.IsValidName(drag.File.Name))
                    {
                        throw new IOException(LocalizationService.Current.Get(UiKeys.InternetFileInvalidName));
                    }

                    e.Pointer.Capture(null);
                    await new LinuxDirectSaveDrag(drag.File.Name, path => SaveDroppedFileAsync(drag.File, path)).RunAsync(PlatformImpl);
                }
                else if (OperatingSystem.IsMacOS() &&
                         TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } window)
                {
                    if (!MacFilePromiseDrag.IsValidName(drag.File.Name))
                    {
                        throw new IOException(LocalizationService.Current.Get(UiKeys.InternetFileInvalidName));
                    }

                    e.Pointer.Capture(null);
                    await new MacFilePromiseDrag(drag.File.Name, path => SaveDroppedFileAsync(drag.File, path),
                        error => _ = RunUiActionAsync(() => Task.FromException(error))).RunAsync(window.Handle);
                }
                else
                {
                    // Start a native feedback-only drag on desktops with no file-promise protocol.
                    await DragDrop.DoDragDropAsync(drag.Press, new DataTransfer(), DragDropEffects.None);
                    throw new PlatformNotSupportedException(LocalizationService.Current.Get(UiKeys.InternetFileDragUnavailable));
                }
            }
            finally
            {
                internetFileDragActive = false;
            }
        });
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
                await InternetSourceRefreshService.CopyInternetSourceFileAsync(file, target, cancellation.Token);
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
