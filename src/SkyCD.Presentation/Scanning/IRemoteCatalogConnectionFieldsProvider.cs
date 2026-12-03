using Avalonia.Controls;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Scanning;

/// <summary>Lets a connector extend the remote connection form with its own Avalonia controls.</summary>
public interface IRemoteCatalogConnectionFieldsProvider
{
    /// <summary>
    /// Creates a fresh control for the selected protocol. The control can bind to the supplied
    /// connection state or use plugin-owned state. Return null when no extra fields are needed.
    /// </summary>
    Control? CreateConnectionFields(LoginDialogViewModel connection);
}
