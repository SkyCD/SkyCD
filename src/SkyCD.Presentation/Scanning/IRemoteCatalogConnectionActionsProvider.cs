using Avalonia.Controls;
using SkyCD.Presentation.ViewModels;

namespace SkyCD.Presentation.Scanning;

/// <summary>Lets a connector supply the actions below its connection fields.</summary>
public interface IRemoteCatalogConnectionActionsProvider
{
    /// <summary>Creates a fresh action control or returns null to leave the section empty.</summary>
    Control? CreateConnectionActions(AddToListDialogViewModel connection);
}
