using Avalonia.Controls;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Scanning;

/// <summary>Allows a protocol connector to supply the connection section in Add To List.</summary>
public interface IRemoteCatalogConnectionFormProvider
{
    /// <summary>Creates a fresh control for the dialog and binds it to its connection state.</summary>
    Control CreateConnectionForm(AddToListDialogViewModel context);
}
