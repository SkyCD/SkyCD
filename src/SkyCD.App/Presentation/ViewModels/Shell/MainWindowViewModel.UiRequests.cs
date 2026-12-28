using System;

namespace SkyCD.Presentation.ViewModels;

public partial class MainWindowViewModel
{
    internal bool RequestAbout() => RaiseUiRequest(AboutRequested);

    internal bool RequestNewCatalog() => RaiseUiRequest(NewCatalogRequested);

    internal bool RequestOpenCatalog() => RaiseUiRequest(OpenCatalogRequested);

    internal bool RequestOptions(Func<OptionsDialogRequestedEventArgs> createRequest)
    {
        if (OptionsRequested is not { } handler)
        {
            return false;
        }

        handler(this, createRequest());
        return true;
    }

    internal bool RequestSaveCatalog() => RaiseUiRequest(SaveCatalogRequested);

    internal void RequestAddToList() => AddToListRequested?.Invoke(this, EventArgs.Empty);

    internal void RequestExit() => ExitRequested?.Invoke(this, EventArgs.Empty);

    internal void RequestExportCatalog() => ExportCatalogRequested?.Invoke(this, EventArgs.Empty);

    internal void RequestFindCatalog() => FindCatalogRequested?.Invoke(this, EventArgs.Empty);

    internal void RequestSaveCatalogAs() => SaveCatalogAsRequested?.Invoke(this, EventArgs.Empty);

    private bool RaiseUiRequest(EventHandler? handler)
    {
        if (handler is null)
        {
            return false;
        }

        handler(this, EventArgs.Empty);
        return true;
    }
}
